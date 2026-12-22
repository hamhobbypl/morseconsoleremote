using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Text.RegularExpressions;

namespace FT710Local {
sealed class PiRadio : IDisposable {
    readonly string port;
    readonly int baud,stopBits;
    readonly Thread worker;
    readonly BlockingCollection<Action<RadioProtocol,Cat>> commands =
        new BlockingCollection<Action<RadioProtocol,Cat>>(16);
    volatile bool stopping;
    public volatile bool Connected,Standby,Busy,PowerPending;
    public volatile int PowerSetting=-1,PreampSetting=-1,ScopeModeSetting=-1,PowerRaw=-1,SwrRaw=-1;
    public volatile RadioState State;
    public volatile string RadioId;
    public PiRadio(string port,int baud,int stopBits) {
        this.port=port;this.baud=baud;this.stopBits=stopBits;
        worker=new Thread(Run){IsBackground=true,Name="FT-710 CAT"};
        worker.Start();
    }
    public void Queue(Action<RadioProtocol,Cat> command) {
        if(!commands.TryAdd(command))throw new InvalidOperationException("CAT queue full.");
    }
    public void SetPowerState(bool on) {
        if(PowerPending)throw new InvalidOperationException("Radio power command is pending.");
        if(!on&&!Connected&&!Standby)throw new InvalidOperationException("Radio state unavailable.");
        PowerPending=true;
        try {
            Queue((protocol,cat)=>{
                try {
                    if(on&&!Connected) {
                        RadioId=null;
                        RadioId=protocol.PowerOnRig(()=>stopping,Thread.Sleep);
                        Connected=true;Standby=false;
                    } else if(!on&&Connected) {
                        protocol.PowerOffRig();
                        Connected=false;Standby=true;State=null;
                    }
                } finally {PowerPending=false;}
            });
        } catch {PowerPending=false;throw;}
    }
    void Run() {
        while(!stopping) {
            try {
                using(var cat=new Cat()) {
                    cat.Open(port,baud,stopBits);
                    var protocol=new RadioProtocol(cat,RadioProfile.All[0],0);
                    DateTime nextIdentify=DateTime.MinValue,nextSettings=nextIdentify;
                    while(!stopping) {
                        Action<RadioProtocol,Cat> command;
                        if(commands.TryTake(out command)) {
                            Busy=true;
                            try {command(protocol,cat);}
                            catch(Exception error){Console.Error.WriteLine("CAT command: "+error.Message);}
                            finally {Busy=false;}
                        }
                        if(!Connected&&!Standby&&DateTime.UtcNow>=nextIdentify) {
                            RadioId=null;
                            try {RadioId=protocol.Identify();Connected=true;}
                            catch(TimeoutException) {}
                            nextIdentify=DateTime.UtcNow.AddSeconds(1);
                        }
                        if(Connected) {
                            try {
                                bool supported=RadioProtocol.IsSupportedId(RadioId);
                                var current=supported?protocol.Snapshot():protocol.SnapshotVfo();
                                if(supported){
                                    if(current.Tx==0&&DateTime.UtcNow>=nextSettings) {
                                        PowerSetting=ReadOptional(protocol.ReadPower);
                                        PreampSetting=ReadOptional(protocol.ReadPreamp);
                                        ScopeModeSetting=ReadOptional(protocol.ReadScopeMode);
                                        nextSettings=DateTime.UtcNow.AddMilliseconds(1500);
                                    }
                                    if(current.Tx!=0) {
                                        PowerRaw=ReadOptional(()=>ReadMeter(cat,5));
                                        SwrRaw=ReadOptional(()=>ReadMeter(cat,6));
                                    }
                                    if(current.Tx==0)current.BreakIn=ReadOptional(protocol.ReadBreakIn);
                                }
                                State=current;
                            } catch(TimeoutException) {Connected=false;State=null;}
                        }
                        Thread.Sleep(Connected?150:60);
                    }
                }
            } catch(Exception error) {
                Connected=false;State=null;
                Console.Error.WriteLine("CAT: "+error.Message);
                Thread.Sleep(750);
            }
        }
    }
    static int ReadOptional(Func<int> read) {
        try{return read();}catch{return -1;}
    }
    static int ReadMeter(Cat cat,int kind) {
        var prefix="RM"+kind;
        var response=cat.Query(prefix+";",prefix);
        if(!Regex.IsMatch(response,"^"+prefix+@"\d{3}(?:000)?;$"))return -1;
        int raw=int.Parse(response.Substring(3,3));
        return raw<=255?raw:-1;
    }
    public void Dispose(){stopping=true;worker.Join();}
}
}

