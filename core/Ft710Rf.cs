using System;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
namespace FT710Local {
public sealed class RfFrame {
    internal byte[] DiagnosticPacket;public readonly bool Simulated,SpanFromCat;public readonly byte[] Levels;public readonly long StartHz,SpanHz,Frequency,NominalSpanHz;public readonly int Mode;public readonly DateTime Received=DateTime.UtcNow;
    RfFrame(byte[] levels,long start,long span,long frequency,int mode,long nominal,bool simulated=false,bool spanFromCat=false){SpanFromCat=spanFromCat;Simulated=simulated;NominalSpanHz=nominal;Levels=levels;StartHz=start;SpanHz=span;Frequency=frequency;Mode=mode;}
    internal RfFrame ShiftedHistory(int bins,int shift){return new RfFrame(Levels,StartHz-(long)Math.Round(shift*SpanHz/(double)bins),SpanHz,Frequency,Mode,NominalSpanHz);}
    public static RfFrame TxPreview(long frequency,long span,bool keyed){
        span=Math.Max(1000,span);var levels=new byte[850];double sigma=Math.Max(1.3,35.0*849/span);
        if(keyed)for(int i=0;i<levels.Length;i++){double d=(i-424.5)/sigma;levels[i]=(byte)Math.Round(225*Math.Exp(-.5*d*d));}
        return new RfFrame(levels,frequency-span/2,span,frequency,4,span,true);
    }
    static bool ReadBcdFrequency(byte[] data,int start,int bytes,out long frequency){
        frequency=0;
        for(int i=start;i<start+bytes;i++){
            int hi=data[i]>>4,lo=data[i]&15;if(hi>9||lo>9)return false;
            frequency=frequency*100+hi*10+lo;
        }
        return true;
    }
    internal static bool InReceiveRange(long frequency){return frequency>=30000&&frequency<=75000000;}
    public static RfFrame Parse(byte[] data,int count,int catSpan=-1,long catFrequency=0,bool bridgeMetadata=false){
        if(data==null || count!=4096 || data.Length<count)return null;
        for(int i=4080;i<4096;i+=4)if(data[i]!=255 || data[i+1]!=1 || data[i+2]!=238 || data[i+3]!=1)return null;
        // Captures confirm that bits 0x40 and 0x80 are independent of the span index.
        // Keep the lower six bits; do not silently discard other unknown bits.
        int m=2900,code=data[m+32]&0x3f,mode=data[m+17];long[] spans={1000,2000,5000,10000,20000,50000,100000,200000,500000,1000000};
        if(mode>10)return null;
        long frequency,frequency4,frequency5;bool valid4=ReadBcdFrequency(data,m+64,4,out frequency4)&&InReceiveRange(frequency4);
        bool valid5=ReadBcdFrequency(data,m+64,5,out frequency5)&&InReceiveRange(frequency5);
        bool catMatches=InReceiveRange(catFrequency);
        if(catMatches&&valid4&&Math.Abs(catFrequency-frequency4)<=10)frequency=frequency4;
        else if(catMatches&&valid5&&Math.Abs(catFrequency-frequency5)<=10)frequency=frequency5;
        else if(bridgeMetadata&&valid4)frequency=frequency4;
        else if(data[m+64]==0&&valid5)frequency=frequency5;
        else if(valid4)frequency=frequency4;
        else if(valid5)frequency=frequency5;
        else return null;
        bool catSpanMatches=catSpan>=0&&catSpan<spans.Length&&catMatches&&Math.Abs(catFrequency-frequency)<=10;
        bool fallback;
        if(bridgeMetadata){
            // The bridge uses CAT span when it matches the embedded frequency; otherwise its span byte is offset by one.
            if(catSpanMatches){code=catSpan;fallback=true;}
            else{code=Math.Min(spans.Length-1,code+1);fallback=(data[m+32]&0x3f)>=spans.Length;}
        }else{
            fallback=code>=spans.Length;
            if(fallback){if(!catSpanMatches)return null;code=catSpan;}
        }
        // 710 normal CENTER: measured 79 bins per 1 kHz at nominal 10 kHz,
        // and 79 bins per 2 kHz at nominal 20 kHz (both tuning directions).
        // 850 bins have 849 intervals; nominal span spans about 790 intervals.
        long nominal=spans[code],span=(mode==4||mode==7||mode==10)?(long)Math.Round(nominal*849.0/790):nominal,start=frequency-span/2;
        if(mode==1 || mode==2 || mode>=6){start=((long)data[m+144]<<24)|((long)data[m+145]<<16)|((long)data[m+146]<<8)|data[m+147];if(start<=0 || start>75000000)return null;}
        // CURSOR (mode 7) and FIX (mode 10) report the nominal left edge; the 850 RF bins
        // include extra coverage on both sides. Expand around the nominal midpoint.
        // Captures confirm 20 kHz CURSOR: -747 Hz; 100 kHz FIX: -3734 Hz at the left.
        if(mode==7||mode==10)start-=(span-nominal)/2;
        var bins=new byte[850];for(int i=0;i<bins.Length;i++)bins[i]=(byte)(255-data[i]);
        return new RfFrame(bins,start,span,frequency,mode,nominal,false,fallback){DiagnosticPacket=RfAxisCapture.Enabled?(byte[])data.Clone():null};
    }
}
// Recover fixed-length RF frames after partial reads; the bridge raw mode can sync on the radio's zero trailer.
public sealed class RfFrameAssembler {
 static readonly byte[] frameMarker={255,1,238,1,255,1,238,1,255,1,238,1,255,1,238,1};
 readonly bool allowZeroTrailer,bridgeMetadata,requireCatFrequency;
 readonly RfAxisCapture axisCapture=new RfAxisCapture();
    public long BytesFed,SyncCandidates,ZeroTrailerCandidates,InvalidFrames,FramesParsed,MetadataFallbacks;public int LastSpanFlags;public string LastRejected;readonly byte[] pending=new byte[8192],packet=new byte[4096];int length;
    public RfFrameAssembler(bool acceptZeroTrailer=false,bool useBridgeMetadata=false,bool requireCatFrequency=false){allowZeroTrailer=acceptZeroTrailer;bridgeMetadata=useBridgeMetadata;this.requireCatFrequency=requireCatFrequency;}
    public void Clear(){length=0;}
    public RfFrame Feed(byte[] input,int count,int catSpan=-1,long catFrequency=0,int catMode=-1){
        if(count<0 || count>input.Length || count>4096)throw new ArgumentOutOfRangeException("count");
        BytesFed+=count;Array.Copy(input,0,pending,length,count);length+=count;RfFrame latest=null;int used=0;
        for(int end=4096;end<=length;end++){
            bool marker=true,zero=true;for(int i=end-16;i<end;i++){
                if(pending[i]!=0)zero=false;
                if(pending[i]!=frameMarker[(i-(end-16))])marker=false;
            }
            if(!marker&&(!allowZeroTrailer||!zero))continue;
            SyncCandidates++;if(zero&&!marker)ZeroTrailerCandidates++;Array.Copy(pending,end-4096,packet,0,4096);
            if(zero&&!marker)Array.Copy(frameMarker,0,packet,4080,16);
            var parsed=RfFrame.Parse(packet,4096,catSpan,catFrequency,bridgeMetadata);
            if(parsed==null||(requireCatFrequency&&(!RfFrame.InReceiveRange(catFrequency)||Math.Abs(parsed.Frequency-catFrequency)>10||catMode<0||parsed.Mode!=catMode))){InvalidFrames++;LastRejected="mode="+packet[2917]+" spanCode="+packet[2932]+" spanIndex="+(packet[2932]&0x3f)+" spanFlags=0x"+(packet[2932]&0xc0).ToString("X2")+" frequencyBCD="+BitConverter.ToString(packet,2964,5);continue;}
            axisCapture.Observe(packet,parsed);FramesParsed++;LastSpanFlags=packet[2932]&0xc0;if(parsed.SpanFromCat)MetadataFallbacks++;
            latest=parsed;used=end;end+=4095;
        }
        if(used>0){Array.Copy(pending,used,pending,0,length-used);length-=used;}
        if(length>4095){Array.Copy(pending,length-4095,pending,0,4095);length=4095;}
        return latest;
    }
}
// A synchronized packet is evidence that USB is alive even if metadata is unsupported.
public sealed class RfReceiveHealth {
 long seen;DateTime lastSync;
 public void Reset(DateTime now,long candidates){lastSync=now;seen=candidates;}
 public void Observe(DateTime now,long candidates){if(candidates!=seen){lastSync=now;seen=candidates;}}
 public double SyncAge(DateTime now){return Math.Max(0,(now-lastSync).TotalSeconds);}
 public bool Stalled(DateTime now,bool confirmed){return SyncAge(now)>(confirmed?3:8);}
}
// Owns the RF USB input exclusively on one background thread. Never opens CAT or audio.
public sealed class Ft710Rf : IDisposable {

    [DllImport("libft4222.so",CharSet=CharSet.Ansi)] static extern uint FT_OpenEx(string name,uint flags,out IntPtr handle);
    [DllImport("libft4222.so")] static extern uint FT_CreateDeviceInfoList(out uint count);
    [DllImport("libft4222.so",CharSet=CharSet.Ansi)] static extern uint FT_GetDeviceInfoDetail(uint index,out uint flags,out uint type,out uint id,out uint location,System.Text.StringBuilder serial,System.Text.StringBuilder description,out IntPtr handle);
    static void LogDevices(){try{uint count;uint result=FT_CreateDeviceInfoList(out count);Log("FTDI ENUM result="+result+" count="+count);for(uint i=0;result==0&&i<Math.Min(count,32);i++){uint flags,type,id,location;IntPtr handle;var serial=new System.Text.StringBuilder(64);var description=new System.Text.StringBuilder(128);uint code=FT_GetDeviceInfoDetail(i,out flags,out type,out id,out location,serial,description,out handle);Log("FTDI DEVICE index="+i+" code="+code+" flags="+flags+" type="+type+" id="+id.ToString("X")+" description="+description);}}catch(Exception e){Log("FTDI ENUM ERROR "+e.Message);}}
    [DllImport("libft4222.so")] static extern uint FT_Purge(IntPtr handle,uint mask);
    [DllImport("libft4222.so")] static extern uint FT_Close(IntPtr handle);
    [DllImport("libft4222.so")] static extern uint FT_SetTimeouts(IntPtr handle,uint read,uint write);
    [DllImport("libft4222.so")] static extern uint FT_SetLatencyTimer(IntPtr handle,byte value);
    [DllImport("libft4222.so",CallingConvention=CallingConvention.Cdecl)] static extern uint FT4222_SPIMaster_Init(IntPtr h,int io,int divider,int polarity,int phase,byte slaves);
    [DllImport("libft4222.so",CallingConvention=CallingConvention.Cdecl)] static extern uint FT4222_SetClock(IntPtr h,int clock);
    [DllImport("libft4222.so",CallingConvention=CallingConvention.Cdecl)] static extern uint FT4222_UnInitialize(IntPtr h);
    [DllImport("libft4222.so",CallingConvention=CallingConvention.Cdecl)] static extern uint FT4222_SPIMaster_SingleRead(IntPtr h,[Out] byte[] data,ushort length,out ushort read,[MarshalAs(UnmanagedType.I1)] bool endTransaction);
    readonly object gate=new object();readonly AutoResetEvent wake=new AutoResetEvent(false);readonly Thread worker;
    sealed class CatScopeHint {public int Span,Mode;public long Frequency;public DateTime At;}
    readonly string rfTransport,rawUsbDevice;readonly int rawUsbBaud;
    volatile string activeTransport;
    volatile CatScopeHint catHint;
    public void SetCatScopeHint(int span,long frequency,int mode){catHint=span>=0&&span<10&&frequency>=30000&&frequency<=75000000?new CatScopeHint{Span=span,Frequency=frequency,Mode=mode,At=DateTime.UtcNow}:null;}
    volatile bool enabled,stopped,tx;RfFrame latest;string status="RF inactive";long version;
    static void Log(string text){DeviceDiagnostics.Write("rf-diagnostics.log",text);}public static int NextDivider(int divider){return divider>=6||divider<3?3:divider+1;}
    public Ft710Rf(string transport,string device,int baud){rfTransport=transport;activeTransport=ResolveTransport(transport,null);rawUsbDevice=device;rawUsbBaud=baud;Log("START version="+typeof(Ft710Rf).Assembly.GetName().Version+" OS="+Environment.OSVersion+" culture="+System.Globalization.CultureInfo.CurrentCulture.Name+" source="+transport+" savedDivider="+ReadDivider());worker=new Thread(Run){IsBackground=true,Name="710 RF spectrum"};worker.Start();}
    internal static string ResolveTransport(string configured,string radioId){
        if(configured!="auto")return configured;
        if(radioId=="0761")return "usbCdc";
        if(radioId=="0800")return "ft4222";
        return null;
    }
    public void SetRadioId(string radioId){
        string selected=ResolveTransport(rfTransport,radioId);
        lock(gate){
            if(stopped||selected==activeTransport)return;
            activeTransport=selected;latest=null;version++;status=selected==null?"Waiting for CAT radio ID...":"Switching RF to "+selected;wake.Set();
        }
        Log("TRANSPORT radioId="+radioId+" source="+(selected??"waiting"));
    }
    public void Enable(bool value){lock(gate){if(stopped)return;enabled=value;if(!value){latest=null;status="RF inactive";}wake.Set();}}
    public void PauseForTx(bool value){tx=value;}
    public string Status {get{lock(gate)return status;}}
    public string ActiveTransport {get{return activeTransport;}}
    public RfFrame ReadLatest(){lock(gate)return latest;}
    public RfFrame Read(ref long seen){lock(gate){if(version==seen)return null;seen=version;return latest;}}
    void State(string value){bool changed;lock(gate){changed=status!=value;status=value;}if(changed)Log("STATE "+value);}
    static void Check(uint result,string action){if(result!=0)throw new IOException(action+" (FTDI "+result+")");}
    readonly string usbConfig=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rf-usb.txt");
    int ReadDivider(){try{int value;if(int.TryParse(File.ReadAllText(usbConfig).Trim(),out value) && value>=3 && value<=6)return value;}catch{}return 4;}
    void SaveDivider(int divider){try{File.WriteAllText(usbConfig,divider.ToString());}catch{}}
    public int Reconnects {get;private set;}public string LastError {get;private set;}
    void Run(){
        try{while(!stopped){
            string transport=activeTransport;
            if(transport==null){State(enabled?"Waiting for CAT radio ID...":"RF inactive");wake.WaitOne();continue;}
            if(transport=="rawUsb"||transport=="usbCdc")RunUsbCdc(transport);else RunFt4222();
        }}finally{lock(gate){stopped=true;enabled=false;wake.Dispose();}}
    }
    void RunFt4222(){IntPtr handle=IntPtr.Zero;bool loaded=false,confirmed=false,saved=false;int divider=ReadDivider(),valid=0;var bytes=new byte[4096];var assembler=new RfFrameAssembler();var health=new RfReceiveHealth();DateTime good=DateTime.UtcNow,opened=good,nextStats=good;long reads=0,receivedBytes=0,empty=0;bool sampled=false;
        try{while(!stopped&&activeTransport=="ft4222"){
            if(!enabled || tx){Close(ref handle);assembler.Clear();if(tx && enabled)State("RF paused during TX");wake.WaitOne(50);continue;}
            try{
                if(!loaded){loaded=true;}
                if(handle==IntPtr.Zero){
                    Log("OPEN FT4222 A divider="+divider);State("Opening FT4222 A...");Check(FT_OpenEx("FT4222 A",2,out handle),"FT4222 unavailable or busy");
                    Check(FT_SetTimeouts(handle,200,200),"Timeout setup");Check(FT_SetLatencyTimer(handle,2),"Latency setup");Check(FT_Purge(handle,3),"USB buffer reset");
                    Check(FT4222_SetClock(handle,1),"SPI clock");Check(FT4222_SPIMaster_Init(handle,1,divider,1,0,1),"SPI init");
                    assembler.Clear();valid=0;confirmed=saved=false;opened=good=nextStats=DateTime.UtcNow;health.Reset(opened,assembler.SyncCandidates);sampled=false;State("Synchronizing RF USB...");wake.WaitOne(100);continue;
                }
                ushort count;uint code=FT4222_SPIMaster_SingleRead(handle,bytes,4096,out count,false);
                reads++;receivedBytes+=count;if(count==0||code==10)empty++;if(!sampled&&count>0){sampled=true;Log("READ code="+code+" bytes="+count+" prefix="+BitConverter.ToString(bytes,0,Math.Min(32,(int)count)));}if(DateTime.UtcNow>=nextStats){Log("STATS divider="+divider+" reads="+reads+" bytes="+receivedBytes+" empty="+empty+" sync="+assembler.SyncCandidates+" rejected="+assembler.InvalidFrames+" frames="+assembler.FramesParsed+" fallback="+assembler.MetadataFallbacks+" spanFlags=0x"+assembler.LastSpanFlags.ToString("X2")+" lastSyncAge="+health.SyncAge(DateTime.UtcNow).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+" lastRejected="+assembler.LastRejected+" lastGoodAge="+(DateTime.UtcNow-good).TotalSeconds.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture));nextStats=DateTime.UtcNow.AddSeconds(3);}if(code!=0 && code!=10)throw new IOException("RF read error "+code);
                var hint=catHint;bool hintFresh=hint!=null&&(DateTime.UtcNow-hint.At).TotalSeconds<2;
                RfFrame frame=code==0 && count>0?assembler.Feed(bytes,count,hintFresh?hint.Span:-1,hintFresh?hint.Frequency:0):null;health.Observe(DateTime.UtcNow,assembler.SyncCandidates);
                if(frame!=null){good=DateTime.UtcNow;valid++;if(valid>=3&&!confirmed){confirmed=true;Log("SYNCHRONIZED divider="+divider+" frequency="+frame.Frequency+" span="+frame.SpanHz);}
                    if(confirmed)lock(gate){if(enabled&&!tx&&activeTransport=="ft4222"){latest=frame;version++;status="RF FT4222";}}
                    if(!saved && valid>=30 && (DateTime.UtcNow-opened).TotalSeconds>=2){SaveDivider(divider);saved=true;}
                }else if(health.Stalled(DateTime.UtcNow,confirmed))throw new IOException("No synchronized RF frames: check SCU-LAN10 and USB");
                else if((DateTime.UtcNow-good).TotalSeconds>=3&&health.SyncAge(DateTime.UtcNow)<1){LastError="RF USB synchronized, unsupported metadata: "+assembler.LastRejected;State("RF USB synchronized · unsupported metadata");}
                wake.WaitOne(frame==null?2:4);
            }catch(Exception e){LastError=e.Message;Reconnects++;Log("ERROR reconnect="+Reconnects+" divider="+divider+" "+e.ToString());if(handle!=IntPtr.Zero)divider=NextDivider(divider);Close(ref handle);assembler.Clear();State(e is DllNotFoundException?"FTDI driver missing":e.Message);wake.WaitOne(1500);}
        }}finally{Close(ref handle);}
    }
    void RunUsbCdc(string transport){
        bool raw=transport=="rawUsb";SerialPort port=null;var bytes=new byte[4096];
        // MODE_DIAG=2 keeps the SPI's zero-filled 16-byte trailer for raw-stream resynchronization.
        var assembler=new RfFrameAssembler(raw,true,raw);var health=new RfReceiveHealth();
        DateTime good=DateTime.UtcNow,nextStats=good;long reads=0,receivedBytes=0,empty=0;int valid=0;bool confirmed=false,sampled=false;
        try{while(!stopped&&activeTransport==transport){
            if(!enabled||tx){CloseRaw(ref port);assembler.Clear();if(tx&&enabled)State("RF paused during TX");wake.WaitOne(50);continue;}
            try{
                if(port==null){
                    State("Opening USB CDC "+rawUsbDevice+"...");
                    port=new SerialPort(rawUsbDevice,rawUsbBaud,Parity.None,8,StopBits.One){Handshake=Handshake.None,DtrEnable=true,RtsEnable=true,ReadTimeout=200};
                    port.Open();port.DiscardInBuffer();assembler.Clear();valid=0;confirmed=sampled=false;good=DateTime.UtcNow;nextStats=good;
                    health.Reset(good,assembler.SyncCandidates);State("Synchronizing RF USB...");continue;
                }
                int count=0;try{count=port.Read(bytes,0,bytes.Length);}catch(TimeoutException){}
                reads++;if(count==0)empty++;else receivedBytes+=count;
                if(!sampled&&count>0){sampled=true;Log("USB CDC READ mode="+(raw?"raw":"framed")+" bytes="+count+" prefix="+BitConverter.ToString(bytes,0,Math.Min(32,count)));}
                if(DateTime.UtcNow>=nextStats){
                    Log("USB CDC STATS mode="+(raw?"raw":"framed")+" device="+rawUsbDevice+" reads="+reads+" bytes="+receivedBytes+" empty="+empty+
                        " sync="+assembler.SyncCandidates+" zeroTrailer="+assembler.ZeroTrailerCandidates+" rejected="+assembler.InvalidFrames+" frames="+assembler.FramesParsed+" lastRejected="+assembler.LastRejected);
                    nextStats=DateTime.UtcNow.AddSeconds(3);
                }
                var hint=catHint;bool hintFresh=hint!=null&&(DateTime.UtcNow-hint.At).TotalSeconds<2;
                RfFrame frame=count>0?assembler.Feed(bytes,count,hintFresh?hint.Span:-1,hintFresh?hint.Frequency:0,hintFresh?hint.Mode:-1):null;
                health.Observe(DateTime.UtcNow,assembler.SyncCandidates);
                if(frame!=null){
                    valid++;good=DateTime.UtcNow;
                    if(valid>=3&&!confirmed){confirmed=true;Log("SYNCHRONIZED USB CDC frequency="+frame.Frequency+" span="+frame.SpanHz);}
                    if(confirmed)lock(gate){if(enabled&&!tx&&activeTransport==transport){latest=frame;version++;status=raw?"RF raw USB CDC":"RF USB CDC";}}
                }else if(health.Stalled(DateTime.UtcNow,confirmed))throw new IOException("No synchronized RF frames: check the USB CDC bridge");
                else if((DateTime.UtcNow-good).TotalSeconds>=3&&health.SyncAge(DateTime.UtcNow)<1){
                    LastError="RF USB synchronized, unsupported metadata: "+assembler.LastRejected;
                    State("RF USB synchronized · unsupported metadata");
                }
                wake.WaitOne(frame==null?2:4);
            }catch(Exception e){
                LastError=e.Message;Reconnects++;Log("USB CDC ERROR reconnect="+Reconnects+" "+e.ToString());CloseRaw(ref port);assembler.Clear();State(e.Message);wake.WaitOne(1500);
            }
        }}finally{CloseRaw(ref port);}
    }
    static void CloseRaw(ref SerialPort port){if(port==null)return;try{port.Close();}catch{}try{port.Dispose();}catch{}port=null;}
    static void Close(ref IntPtr h){if(h==IntPtr.Zero)return;try{FT4222_UnInitialize(h);}catch{}try{FT_Close(h);}catch{}h=IntPtr.Zero;}
    public void Dispose(){lock(gate){if(stopped)return;stopped=true;enabled=false;wake.Set();}if(Thread.CurrentThread!=worker)worker.Join(500);}
}
}






