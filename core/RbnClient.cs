using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Drawing;

namespace FT710Local {
public sealed class CwSpot {
    public string Call,Reporter;public StationRegion Region;public long Frequency;public int Snr,Wpm;public DateTime Time,ReceivedAt;
    public bool IsFresh(DateTime now,int holdSeconds=120){var stamp=ReceivedAt==default(DateTime)?Time:ReceivedAt;return now>=stamp && (now-stamp).TotalSeconds<holdSeconds;}
    static readonly Regex linePattern=new Regex(@"^DX de ([A-Z0-9/#-]+):\s+(\d+(?:\.\d+)?)\s+([A-Z0-9/]+)\s+CW\s+(-?\d+) dB\s+(\d+) WPM\s+(CQ|TEST)\s+(\d{2})(\d{2})Z\s*$",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    public static CwSpot Parse(string line,DateTime now){
        if(line==null || line.Length>256)return null;var m=linePattern.Match(line);if(!m.Success)return null;
        double khz;int snr,wpm,hh,mm;if(!double.TryParse(m.Groups[2].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out khz) || khz<30 || khz>75000 || !Int32.TryParse(m.Groups[4].Value,out snr) || !Int32.TryParse(m.Groups[5].Value,out wpm) || !Int32.TryParse(m.Groups[7].Value,out hh) || !Int32.TryParse(m.Groups[8].Value,out mm) || hh>23 || mm>59 || wpm<1 || wpm>100 || m.Groups[3].Value.Length>20 || !CwTokens.IsCallsign(m.Groups[3].Value))return null;
        DateTime stamp=now.Date.AddHours(hh).AddMinutes(mm);if(stamp>now.AddMinutes(1))stamp=stamp.AddDays(-1);if((now-stamp).TotalMinutes>3)return null;
        return new CwSpot{Region=CallsignRegions.Find(m.Groups[3].Value),Call=m.Groups[3].Value,Reporter=m.Groups[1].Value,Frequency=(long)Math.Round(khz*1000),Snr=snr,Wpm=wpm,Time=stamp,ReceivedAt=now};
    }
}
// Bounded receive-only subscription. The sole application write is the login callsign.
public sealed class RbnClient : IDisposable {
    readonly object gate=new object();readonly Dictionary<string,CwSpot> spots=new Dictionary<string,CwSpot>();
    readonly Thread worker;readonly ManualResetEvent stop=new ManualResetEvent(false);readonly string call;
    volatile bool stopped;TcpClient client;string status="RBN connecting";
    public string Status{get{lock(gate)return status;}}
    void StatusSet(string value){lock(gate)status=value;}
    public RbnClient(string callsign){call=callsign.Trim().ToUpperInvariant();if(!Regex.IsMatch(call,@"^[A-Z0-9/]{3,20}$") || !CwTokens.IsCallsign(call))throw new ArgumentException("Set MY CALLSIGN in Settings for RBN.");worker=new Thread(Run){IsBackground=true,Name="RBN CW spots"};worker.Start();}
    public CwSpot[] Snapshot(int holdSeconds=120){lock(gate){var result=new List<CwSpot>();DateTime now=DateTime.UtcNow;var remove=new List<string>();foreach(var item in spots){if(!item.Value.IsFresh(now,600))remove.Add(item.Key);else if(item.Value.IsFresh(now,holdSeconds))result.Add(item.Value);}foreach(string key in remove)spots.Remove(key);return result.ToArray();}}
    void Run(){int delay=2000;try{while(!stopped){try{
        StatusSet("RBN connecting");using(var socket=new TcpClient()){
            lock(gate){if(stopped)return;client=socket;}
            var pending=socket.BeginConnect("telnet.reversebeacon.net",7000,null,null);using(var handle=pending.AsyncWaitHandle){int result=WaitHandle.WaitAny(new WaitHandle[]{stop,handle},6000);if(result==0)return;if(result==WaitHandle.WaitTimeout)throw new IOException("Connection timeout");socket.EndConnect(pending);}
            socket.ReceiveTimeout=1000;socket.SendTimeout=2000;using(var stream=socket.GetStream()){
                var login=Encoding.ASCII.GetBytes(call+"\r\n");stream.Write(login,0,login.Length);StatusSet("RBN waiting for spots");delay=2000;
                var line=new StringBuilder();int telnet=0;bool discard=false;DateTime last=DateTime.UtcNow;byte[] buffer=new byte[4096];
                while(!stopped){int count;try{count=stream.Read(buffer,0,buffer.Length);}catch(IOException e){if(stopped)return;var socketError=e.InnerException as SocketException;if(socketError!=null && socketError.SocketErrorCode==SocketError.TimedOut && (DateTime.UtcNow-last).TotalSeconds<90)continue;throw;}
                    if(count==0)throw new IOException("Disconnected");last=DateTime.UtcNow;
                    for(int i=0;i<count;i++){int c=buffer[i];if(telnet==1){telnet=c==250?3:(c>=251 && c<=254?2:0);continue;}if(telnet==2){telnet=0;continue;}if(telnet==3){if(c==255)telnet=4;continue;}if(telnet==4){telnet=c==240?0:3;continue;}if(c==255){telnet=1;continue;}
                        if(c==10 || c==13){if(!discard && line.Length>0){var spot=CwSpot.Parse(line.ToString(),DateTime.UtcNow);if(spot!=null)lock(gate){if(spots.Count>=3000 && !spots.ContainsKey(spot.Call)){string oldest=null;DateTime time=DateTime.MaxValue;foreach(var entry in spots)if(entry.Value.Time<time){time=entry.Value.Time;oldest=entry.Key;}if(oldest!=null)spots.Remove(oldest);}spots[spot.Call]=spot;status="RBN live · "+spots.Count+" CW";}}line.Length=0;discard=false;}
                        else if(c>=32 && c<127 && !discard){if(line.Length>=512){line.Length=0;discard=true;}else line.Append((char)c);}
                    }
                }
            }
        }
    }catch(Exception){if(stopped)return;StatusSet("RBN offline · retrying");}finally{lock(gate)client=null;}
    if(stop.WaitOne(delay))return;delay=Math.Min(30000,delay*2);
    }}finally{stop.Dispose();}}
    public void Dispose(){lock(gate){if(stopped)return;stopped=true;stop.Set();if(client!=null)client.Close();}worker.Join(200);}
}
}
