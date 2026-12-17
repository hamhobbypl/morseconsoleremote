using System;using System.Collections.Generic;using System.Net;using System.Net.Sockets;using System.Threading;
namespace FT710Local {
public static class RemoteAudioPacket {
 public const int Samples=480, Size=992;
 public static byte[] Encode(short[] pcm,int offset,int channels,uint sequence,Guid session,Guid token){var b=new byte[Size];b[0]=77;b[1]=82;b[2]=65;b[3]=1;Buffer.BlockCopy(BitConverter.GetBytes(sequence),0,b,4,4);Buffer.BlockCopy(session.ToByteArray(),0,b,8,8);Buffer.BlockCopy(token.ToByteArray(),0,b,16,16);for(int i=0;i<Samples;i++){int sum=0;for(int c=0;c<channels;c++)sum+=pcm[(offset+i)*channels+c];short v=(short)(sum/channels);b[32+i*2]=(byte)v;b[33+i*2]=(byte)(v>>8);}return b;}
 public static int Duration(byte[] b){return b[3]==2?20:10;}
 public static bool Valid(byte[] b,Guid token){if(b==null||b.Length<33||b.Length>1307||b[0]!=77||b[1]!=82||b[2]!=65||(b[3]!=1&&b[3]!=2)||(b[3]==1&&b.Length!=Size))return false;var key=token.ToByteArray();int diff=0;for(int i=0;i<16;i++)diff|=key[i]^b[16+i];return diff==0;}
}
public sealed class RemoteAudioSender:IDisposable {
 readonly Queue<byte[]> queue=new Queue<byte[]>();readonly AutoResetEvent ready=new AutoResetEvent(false);readonly UdpClient udp;readonly Thread worker;readonly Guid session=Guid.NewGuid(),token;readonly RemoteOpusEncoder encoder;readonly short[] partial;int fill;public readonly bool Opus;volatile bool stopped;uint sequence;public long Sent,Dropped;public string Error;readonly object gate=new object();
 public RemoteAudioSender(IPAddress address,int port,Guid key,bool opus=false){Opus=opus;encoder=opus?new RemoteOpusEncoder():null;partial=new short[opus?960:480];if(address.AddressFamily!=AddressFamily.InterNetwork)throw new ArgumentException("Use an IPv4 LAN / VPN address.");token=key;udp=new UdpClient();udp.Client.SendTimeout=100;udp.Connect(address,port);worker=new Thread(Run){IsBackground=true,Name="Remote audio sender"};worker.Start();}
 public void Push(short[] pcm,int frames,int channels){lock(gate){if(stopped)return;for(int f=0;f<frames;f++){int sum=0;for(int c=0;c<channels;c++)sum+=pcm[f*channels+c];partial[fill++]=(short)(sum/channels);if(fill!=partial.Length)continue;fill=0;var b=new byte[32+partial.Length*2];b[0]=77;b[1]=82;b[2]=65;b[3]=(byte)(Opus?2:1);Buffer.BlockCopy(BitConverter.GetBytes(sequence++),0,b,4,4);Buffer.BlockCopy(session.ToByteArray(),0,b,8,8);Buffer.BlockCopy(token.ToByteArray(),0,b,16,16);Buffer.BlockCopy(partial,0,b,32,partial.Length*2);if(queue.Count>=4){queue.Dequeue();Interlocked.Increment(ref Dropped);}queue.Enqueue(b);}ready.Set();}}
 void Run(){while(!stopped){byte[] b=null;lock(gate){if(queue.Count>0)b=queue.Dequeue();}if(b==null){ready.WaitOne(50);continue;}try{if(encoder!=null)b=encoder.Encode(b);udp.Send(b,b.Length);Interlocked.Increment(ref Sent);Error=null;}catch(Exception e){if(!stopped)Error=e.Message;}}}
 public void Dispose(){lock(gate){if(stopped)return;stopped=true;queue.Clear();ready.Set();}udp.Close();worker.Join();if(encoder!=null)encoder.Dispose();ready.Dispose();}
}
}


