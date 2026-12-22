using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Web.Script.Serialization;

namespace FT710Local {
sealed class Config {
    public string bind="127.0.0.1", code="", cat="/dev/ttyUSB0", audio="plughw:CARD=CODEC,DEV=0";
    public int port=53711,baud=38400,stopBits=2;
    public string rbnConfig="rbn.cfg", keyerConfig="keyer.json",rfTransport="auto",rfUsbDevice="/dev/ttyACM0";
    public int rfUsbBaud=1000000;
    public bool allowPower=false,rf=true;
}
sealed class Host : IDisposable {
    readonly Config config;
    readonly PiRadio rig;
    readonly Ft710Rf rf;
    readonly PiAudio audio;
    readonly RbnClient rbn;
    readonly RbnCallAssist rbnAssist=new RbnCallAssist();
    readonly object decodeGate=new object();
    long assistFrequency;
    int assistStart;
    string assistPrevious="";
    sealed class DecodeFrame {
        public string Text="",Status="OFF",Marks="";
        public int Fresh,Near;
        public bool Enabled;
        public void SetText(string text){
            text=Regex.Replace(text,@"\[([^\]]*)(?:\]|$)","$1");
            // Count from the end so clipping the API or clearing the client preserves positions.
            int removed=0;
            Text=Regex.Replace(text,"\u0001([A-Z0-9/]+)\u0002",m=>{
                Marks+=(m.Index-removed)+":"+m.Groups[1].Value+" ";
                removed+=2;
                return m.Groups[1].Value;
            });
            int length=Text.Length;
            Marks=Regex.Replace(Marks,@"(\d+):",m=>(length-int.Parse(m.Groups[1].Value))+":");
            if(length>2048)Text=Text.Substring(length-2048);
        }
    }
    volatile DecodeFrame decodedFrame=new DecodeFrame();
    volatile CwStatus decoderStatus;
    readonly CwDecoder decoder=new CwDecoder();
    readonly AudioBandPassFilter fallbackFilter=new AudioBandPassFilter(48000,700,300);
    readonly short[] filteredAudio=new short[960];
    readonly AudioSpectrumGenerator audioSpectrum=new AudioSpectrumGenerator();
    readonly RemoteServer server;
    readonly Timer maintenance;
    RemoteAudioSender sender;
    IPAddress audioPeer;

    public Host(Config config) {
        this.config=config;
        decoder.Configure(600,20,true,-40,true,true);
        rig=new PiRadio(config.cat,config.baud,config.stopBits);
        try {
            if(!string.IsNullOrWhiteSpace(config.rbnConfig)&&File.Exists(config.rbnConfig)){
                var call=File.ReadAllText(config.rbnConfig).Trim().ToUpperInvariant();
                if(call.Length>0)rbn=new RbnClient(call);
            }
            if(config.rf){rf=new Ft710Rf(config.rfTransport,config.rfUsbDevice,config.rfUsbBaud);rf.Enable(true);}
            audio=new PiAudio(config.audio,ConsumeAudio);
            maintenance=new Timer(UpdateCapture,null,0,100);
            server=new RemoteServer(IPAddress.Parse(config.bind),config.port,config.code,Dispatch);
        } catch {Dispose();throw;}
    }

    void UpdateCapture(object unused) {
        var state=rig.State;
        bool rx=state!=null&&state.Tx==0;
        if(rf!=null){
            rf.SetRadioId(rig.RadioId);
            rf.PauseForTx(rig.Standby||rig.PowerPending||state!=null&&state.Tx!=0);
            if(rx&&(state.Vfo=="0"||rf.ActiveTransport!="ft4222"&&state.Vfo=="1"))
                rf.SetCatScopeHint(state.Span,state.Vfo=="0"?state.A:state.B,rig.ScopeModeSetting);
            else rf.SetCatScopeHint(-1,0,-1);
        }
        decoder.SetActive(state==null?!rig.Standby:rx&&(state.Mode=="3"||state.Mode=="7"));
        if(!Monitor.TryEnter(decodeGate))return;
        try {
            var snapshot=decoder.TrySnapshot();
            if(snapshot==null)return;
            decoderStatus=snapshot;
            string text=snapshot.Text;
            bool online=rig.Connected&&state!=null;
            long frequency=online?(state.Vfo=="0"?state.A:state.Vfo=="1"?state.B:0):0;
            if(frequency!=assistFrequency||text.Length<assistPrevious.Length){
                assistStart=text.Length;
                assistFrequency=frequency;
            }
            assistPrevious=text;
            var frame=new DecodeFrame();
            if(rbn!=null){
                var spots=rbn.Snapshot();
                frame.Fresh=spots.Length;
                string status=rbn.Status;
                frame.Status=status.StartsWith("RBN live")?(spots.Length>0?"LIVE":"WAIT"):status.Contains("offline")?"OFFLINE":"WAIT";
                foreach(var spot in spots)if(Math.Abs(spot.Frequency-frequency)<=RbnCallAssist.RadiusHz)frame.Near++;
                frame.Enabled=frequency>0&&rx&&(state.Mode=="3"||state.Mode=="7");
                if(frame.Enabled){
                int start=Math.Min(assistStart,text.Length);
                while(start>0&&start<text.Length&&!char.IsWhiteSpace(text[start-1]))start++;
                text=text.Substring(0,start)+rbnAssist.Format(text.Substring(start),spots,frequency,DateTime.UtcNow,true);
                }
            }
            frame.SetText(text);
            decodedFrame=frame;
        } finally {Monitor.Exit(decodeGate);}
    }
    void ConsumeAudio(short[] pcm){
        bool fallback=AudioFallbackMode.IsActive(rig.RadioId);
        if(fallback)audioSpectrum.Process(pcm,pcm.Length);
        var stream=Volatile.Read(ref sender);
        if(stream!=null){
            if(fallback){
                fallbackFilter.Process(pcm,filteredAudio,pcm.Length);
                stream.Push(filteredAudio,filteredAudio.Length,1);
            }else stream.Push(pcm,pcm.Length,1);
        }
        decoder.Process(pcm,pcm.Length,1);
    }
    void StopAudio(){
        var previous=Interlocked.Exchange(ref sender,null);
        if(previous!=null)previous.Dispose();
        audioPeer=null;
    }
    static int Number(string value,int min,int max) {
        int n;
        if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n)||n<min||n>max)
            throw new ArgumentException("Expected integer "+min+"–"+max+".");
        return n;
    }
    void CheckKeyerIdle() {
        if(string.IsNullOrEmpty(config.keyerConfig)||!File.Exists(config.keyerConfig))return;
        var settings=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(config.keyerConfig));
        var address=IPAddress.Parse((string)settings["bind"]);
        int port=settings.ContainsKey("port")?(int)settings["port"]:7373;
        var token=settings.ContainsKey("remoteConfig")?config.code:(string)settings["token"];
        using(var udp=new UdpClient()){
            udp.Client.ReceiveTimeout=250;
            udp.Connect(address,port);
            var request=System.Text.Encoding.ASCII.GetBytes(token+" PING");
            udp.Send(request,request.Length);
            IPEndPoint peer=null;
            string reply=System.Text.Encoding.ASCII.GetString(udp.Receive(ref peer));
            if(!Regex.IsMatch(reply,@"^PONG 0 0 [0-9]+$"))
                throw new InvalidOperationException("BK-IN unavailable while the GPIO keyer is busy.");
        }
    }
    static bool OnOff(string value) {
        if(value!="on"&&value!="off")throw new ArgumentException("Expected on or off.");
        return value=="on";
    }

    object Dispatch(RemoteServer source,IPAddress peer,string op,string value) {
        var state=rig.State;
        bool online=rig.Connected&&state!=null;
        bool supportedRadio=RadioProtocol.IsSupportedId(rig.RadioId);
        if(op=="decoderStatus"){
            return decoderStatus;
        }
        if(op=="state"){
            var frame=decodedFrame;
            return new {
                version=1,online,power=rig.Connected?"on":rig.Standby?"off":"unknown",
                busy=rig.PowerPending||rig.Busy,allowPower=config.allowPower,
                aHz=online?(long?)state.A:null,bHz=online?(long?)state.B:null,
                vfo=online&&state.Vfo=="0"?"A":online&&state.Vfo=="1"?"B":null,
                breakIn=supportedRadio&&online&&state.BreakIn>=0?(bool?)(state.BreakIn==1):null,
                split=supportedRadio&&online?(bool?)(state.Split=="1"):null,mode=supportedRadio&&online?state.Mode:null,
                tx=supportedRadio&&online?(int?)state.Tx:null,meter=supportedRadio&&online?(int?)state.Meter:null,
                filterHz=supportedRadio&&online?(int?)state.Width:null,rfWatts=supportedRadio&&online?(int?)rig.PowerSetting:null,
                spanIndex=supportedRadio&&online?(int?)state.Span:null,preamp=supportedRadio&&online?(int?)rig.PreampSetting:null,
                scopeMode=supportedRadio&&online?(int?)rig.ScopeModeSetting:null,
                powerRaw=supportedRadio&&online?(int?)rig.PowerRaw:null,swrRaw=supportedRadio&&online?(int?)rig.SwrRaw:null,decoded=frame.Text,
                rbnStatus=frame.Status,rbnFresh=frame.Fresh,rbnNear=frame.Near,rbnEnabled=frame.Enabled,rbnMarks=frame.Marks
            };
        }
        if(op=="spectrum"){
            if(AudioFallbackMode.IsActive(rig.RadioId)){
                var audioFrame=audioSpectrum.ReadLatest();
                if(audioFrame==null||rig.Standby||(DateTime.UtcNow-audioFrame.ReceivedUtc).TotalSeconds>=1)return null;
                var axis=new AudioSpectrumAxis(online?state:null);
                return new {
                    startHz=axis.StartHz,spanHz=axis.SpanHz,frequencyHz=axis.FrequencyHz,
                    nominalSpanHz=axis.SpanHz,spanFromCat=false,receivedUtc=audioFrame.ReceivedUtc.ToString("o"),
                    mode=-1,source="audio",synthetic=true,axis=axis.Kind,levels=Convert.ToBase64String(audioFrame.Levels)
                };
            }
            var frame=rf==null?null:rf.ReadLatest();
            if(frame==null||rig.Standby||(DateTime.UtcNow-frame.Received).TotalSeconds>=1)return null;
            return new {startHz=frame.StartHz,spanHz=frame.SpanHz,frequencyHz=frame.Frequency,
                nominalSpanHz=frame.NominalSpanHz,spanFromCat=frame.SpanFromCat,
                receivedUtc=frame.Received.ToString("o"),mode=frame.Mode,levels=Convert.ToBase64String(frame.Levels)};
        }
        if(op=="audioStart"){
            var parts=(value??"").Split(':');
            if(parts.Length!=2||(parts[1]!="opus"&&parts[1]!="pcm"))
                throw new ArgumentException("Expected UDP port and codec, e.g. 53710:opus.");
            int port=Number(parts[0],1024,65535);
            var token=Guid.NewGuid();
            var stream=new RemoteAudioSender(peer,port,token,parts[1]=="opus");
            StopAudio();
            Volatile.Write(ref sender,stream);audioPeer=peer;
            return new {token=token.ToString(),codec=parts[1],protocol=parts[1]=="opus"?2:1,port};
        }
        if(op=="audioStop"){
            if(audioPeer!=null&&!audioPeer.Equals(peer))throw new InvalidOperationException("Audio belongs to another client.");
            StopAudio();
            return new {stopped=true};
        }
        if(op=="power"){
            if(rig.RadioId=="0840")throw new InvalidOperationException("Power control is unavailable for radio ID 0840.");
            if(!config.allowPower)throw new InvalidOperationException("Remote radio power is disabled.");
            bool on=OnOff(value);
            if(state!=null&&state.Tx!=0)throw new InvalidOperationException("Radio busy.");
            rig.SetPowerState(on);
            return new {queued=true};
        }
        if(!online||!supportedRadio||state.Tx!=0||rig.PowerPending)
            throw new InvalidOperationException("Connect a supported radio and wait for RX.");
        Action<RadioProtocol> command;
        switch(op) {
            case "frequencyA":case "frequencyB":
                int hz=Number(value,30000,75000000);
                command=p=>p.SetFrequency(op=="frequencyA"?"FA":"FB",hz);break;
            case "vfo":
                if(value!="A"&&value!="B")throw new ArgumentException("Expected A or B.");
                command=p=>p.SelectVfo(value=="A");break;
            case "breakIn":
                bool enabled=OnOff(value);
                if(rig.Busy)throw new InvalidOperationException("BK-IN unavailable while CAT is busy.");
                var completion=new System.Threading.Tasks.TaskCompletionSource<object>();
                var deadline=System.Diagnostics.Stopwatch.StartNew();
                rig.Queue((protocol,cat)=>{
                    try{
                        if(deadline.ElapsedMilliseconds>1000||!rig.Connected||rig.PowerPending)
                            throw new InvalidOperationException("BK-IN unavailable or request expired.");
                        CheckKeyerIdle();
                        protocol.SetBreakIn(enabled);
                        completion.TrySetResult(new {breakIn=enabled});
                    }catch(Exception error){completion.TrySetException(error);}
                });
                try{
                    if(!completion.Task.Wait(3250))throw new TimeoutException("BK-IN confirmation timed out.");
                    return completion.Task.Result;
                }catch(AggregateException error){throw error.GetBaseException();}
            case "split":
                bool split=OnOff(value);
                command=p=>p.SetSplit(split);break;
            case "mode":
                if(value!="CW-U"&&value!="CW-L")throw new ArgumentException("Expected CW-U or CW-L.");
                command=p=>p.SetMode(value=="CW-U"?"3":"7");break;
            case "filter":
                int filter=Number(value,50,4000);
                if(Array.IndexOf(RadioProtocol.Widths(RadioProfile.All[0]),filter)<0)
                    throw new ArgumentException("Unsupported CW filter width.");
                command=p=>p.SetWidth(filter);break;
            case "span":
                int span=Number(value,0,9);
                if(state.Span<0||state.Span>9)throw new InvalidOperationException("RF span unavailable.");
                command=p=>p.SetSpan(span);break;
            case "preamp":
                int preamp=Number(value,0,2);
                if(rig.PreampSetting<0)throw new InvalidOperationException("Preamp unavailable.");
                command=p=>{p.SetPreamp(preamp);rig.PreampSetting=p.ReadPreamp();};break;
            case "scopeMode":
                int mode=Number(value,0,1);
                if(rig.ScopeModeSetting<0)throw new InvalidOperationException("Scope mode unavailable.");
                command=p=>{p.SetScopeMode(mode);rig.ScopeModeSetting=p.ReadScopeMode();};break;
            case "rfPower":
                int watts=Number(value,5,100);
                command=p=>{p.SetPower(watts);rig.PowerSetting=p.ReadPower();};break;
            default:throw new ArgumentException("Unknown operation.");
        }
        rig.Queue((protocol,cat)=>command(protocol));
        return new {queued=true};
    }
    public void Dispose(){
        if(server!=null)server.Dispose();
        if(maintenance!=null)using(var finished=new ManualResetEvent(false)){
            maintenance.Dispose(finished);finished.WaitOne();
        }
        if(rbn!=null)rbn.Dispose();
        if(audio!=null)audio.Dispose();
        StopAudio();
        if(rf!=null)rf.Dispose();
        rig.Dispose();
    }
}

static class Program {
    static int Main(string[] args){
        try {
            if(args.Length!=1)throw new ArgumentException("Usage: mono RaspRemote.exe /path/to/remote.json");
            var config=new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(args[0]));
            IPAddress address;
            if(config==null||!IPAddress.TryParse(config.bind,out address)||address.AddressFamily!=AddressFamily.InterNetwork||address.Equals(IPAddress.Any))
                throw new ArgumentException("Bind to a specific IPv4 address.");
            if(!Regex.IsMatch(config.code??"",@"\A[A-Z0-9]{8}\z")||config.port<1024||config.port>65535||
                !Regex.IsMatch(config.audio??"",@"\A[A-Za-z0-9_:,=.\-]+\z")||
                string.IsNullOrWhiteSpace(config.cat)||config.baud<=0||(config.stopBits!=1&&config.stopBits!=2))
                throw new ArgumentException("Invalid remote.json. Check pairing code, ports and devices.");
            if(config.rfTransport!="auto"&&config.rfTransport!="ft4222"&&config.rfTransport!="usbCdc"&&config.rfTransport!="rawUsb")
                throw new ArgumentException("rfTransport must be auto, ft4222, usbCdc, or rawUsb.");
            if(config.rf&&config.rfTransport!="ft4222"&&
                (string.IsNullOrWhiteSpace(config.rfUsbDevice)||config.rfUsbBaud<1200||config.rfUsbBaud>4000000))
                throw new ArgumentException("USB CDC RF requires a device path and baud rate from 1200 to 4000000.");
            if(!string.IsNullOrWhiteSpace(config.rbnConfig)&&!Path.IsPathRooted(config.rbnConfig))
                config.rbnConfig=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])),config.rbnConfig);
            if(!string.IsNullOrWhiteSpace(config.keyerConfig)&&!Path.IsPathRooted(config.keyerConfig))
                config.keyerConfig=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])),config.keyerConfig);
            using(var quit=new ManualResetEvent(false))
            using(var host=new Host(config)){
                Console.CancelKeyPress+=(s,e)=>{e.Cancel=true;quit.Set();};
                Console.WriteLine("MorseCONSOLE Remote API v1 listening on "+config.bind+":"+config.port);
                quit.WaitOne();
            }
            return 0;
        }catch(Exception error){Console.Error.WriteLine(error.Message);return 1;}
    }
}
}






