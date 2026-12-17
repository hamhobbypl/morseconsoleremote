using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace FT710Local {
sealed class RemoteServer : IDisposable {
    readonly TcpListener listener;
    readonly Thread worker;
    readonly object gate = new object();
    readonly string token;
    readonly Func<RemoteServer,IPAddress,string,string,object> dispatch;
    TcpClient client;
    volatile bool stopped;

    public RemoteServer(IPAddress address,int port,string token,Func<RemoteServer,IPAddress,string,string,object> dispatch) {
        this.token=token;
        this.dispatch=dispatch;
        listener=new TcpListener(address,port);
        listener.Start(8);
        worker=new Thread(Run){IsBackground=true,Name="MorseCONSOLE Remote"};
        worker.Start();
    }

    void Run() {
        var json=new JavaScriptSerializer {MaxJsonLength=65536,RecursionLimit=8};
        while(!stopped) {
            try {
                using(var connection=listener.AcceptTcpClient()) {
                    lock(gate) {
                        if(stopped)return;
                        client=connection;
                    }
                    connection.SendTimeout=1500;
                    connection.NoDelay=true;
                    var stream=connection.GetStream();
                    object reply;
                    try {
                        var buffer=new byte[512];
                        int length=0;
                        var clock=System.Diagnostics.Stopwatch.StartNew();
                        for(;;) {
                            int remaining=1500-(int)clock.ElapsedMilliseconds;
                            if(remaining<=0)throw new IOException("Request timeout.");
                            stream.ReadTimeout=remaining;
                            int next=stream.ReadByte();
                            if(next==10)break;
                            if(next<0||length==buffer.Length)throw new IOException("Invalid request length.");
                            buffer[length++]=(byte)next;
                        }
                        var fields=json.Deserialize<Dictionary<string,string>>(Encoding.UTF8.GetString(buffer,0,length));
                        string supplied,operation,value;
                        if(fields==null||!fields.TryGetValue("token",out supplied)||!Matches(supplied))
                            reply=new {ok=false,error="Unauthorized"};
                        else if(!fields.TryGetValue("op",out operation))
                            reply=new {ok=false,error="Missing operation"};
                        else {
                            fields.TryGetValue("value",out value);
                            reply=new {ok=true,data=dispatch(this,((IPEndPoint)connection.Client.RemoteEndPoint).Address,operation,value)};
                        }
                    } catch(Exception error) {reply=new {ok=false,error=error.Message};}
                    var bytes=Encoding.UTF8.GetBytes(json.Serialize(reply)+"\n");
                    stream.Write(bytes,0,bytes.Length);
                }
            } catch(SocketException) {} catch(IOException) {} catch(ObjectDisposedException) {}
            finally {lock(gate)client=null;}
        }
    }

    bool Matches(string supplied) {
        if(supplied==null||supplied.Length!=token.Length)return false;
        int difference=0;
        for(int i=0;i<token.Length;i++)difference|=supplied[i]^token[i];
        return difference==0;
    }

    public void Dispose() {
        lock(gate) {
            stopped=true;
            listener.Stop();
            if(client!=null)client.Close();
        }
    }
}
}


