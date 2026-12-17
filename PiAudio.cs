using System;
using System.Diagnostics;
using System.Threading;
namespace FT710Local {
sealed class PiAudio : IDisposable {
    readonly string device;
    readonly Action<short[]> accept;
    readonly Thread worker;
    readonly object gate=new object();
    Process capture;
    volatile bool stopping;
    public PiAudio(string device,Action<short[]> accept) {
        this.device=device;this.accept=accept;
        worker=new Thread(Run){IsBackground=true,Name="ALSA capture"};
        worker.Start();
    }
    void Run() {
        var raw=new byte[1920];
        var pcm=new short[960];
        while(!stopping) {
            try {
                lock(gate) {
                    if(stopping)return;
                    capture=Process.Start(new ProcessStartInfo("arecord",
                        "-q -D "+device+" -t raw -f S16_LE -c 1 -r 48000 --period-size=960 --buffer-size=3840"){
                        UseShellExecute=false,RedirectStandardOutput=true
                    });
                }
                var stream=capture.StandardOutput.BaseStream;
                while(!stopping) {
                    int offset=0;
                    while(offset<raw.Length) {
                        int n=stream.Read(raw,offset,raw.Length-offset);
                        if(n==0)throw new System.IO.IOException("ALSA capture ended.");
                        offset+=n;
                    }
                    Buffer.BlockCopy(raw,0,pcm,0,raw.Length);
                    accept(pcm);
                }
            } catch(Exception error) {
                if(!stopping)Console.Error.WriteLine("Audio: "+error.Message);
            } finally {lock(gate){CloseCapture();}}
            if(!stopping)Thread.Sleep(1000);
        }
    }
    void CloseCapture(){
        if(capture==null)return;
        try{if(!capture.HasExited)capture.Kill();capture.WaitForExit();}catch(InvalidOperationException){}
        capture.Dispose();capture=null;
    }
    public void Dispose(){
        lock(gate){stopping=true;if(capture!=null&&!capture.HasExited)capture.Kill();}
        worker.Join();
    }
}
}
