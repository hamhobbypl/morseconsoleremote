using System;using System.IO;using System.Collections.Generic;
namespace FT710Local {
sealed class RfAxisCapture {
 internal static bool Enabled;
 string output;int count;bool failed;readonly Dictionary<int,Tuple<long,long,long,int>> previous=new Dictionary<int,Tuple<long,long,long,int>>();
 public void Observe(byte[] packet,RfFrame frame){if(!Enabled||failed||count>=40)return;Tuple<long,long,long,int> last;bool seen=previous.TryGetValue(frame.Mode,out last);if(seen&&(last.Item4>=12||(Math.Abs(frame.Frequency-last.Item1)<100&&frame.StartHz==last.Item2&&frame.SpanHz==last.Item3)))return;try{if(output==null){output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rf-axis",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));Directory.CreateDirectory(output);}string name=(count++).ToString("D2")+"-mode"+frame.Mode+".bin";File.WriteAllBytes(Path.Combine(output,name),packet);File.AppendAllText(Path.Combine(output,"axis.txt"),DateTime.UtcNow.ToString("o")+" "+name+" frequency="+frame.Frequency+" start="+frame.StartHz+" span="+frame.SpanHz+" nominal="+frame.NominalSpanHz+" spanByte="+packet[2932]+" metadata="+BitConverter.ToString(packet,2900,160)+Environment.NewLine);previous[frame.Mode]=Tuple.Create(frame.Frequency,frame.StartHz,frame.SpanHz,seen?last.Item4+1:1);}catch(Exception error){failed=true;DeviceDiagnostics.Write("rf-diagnostics.log","AXIS CAPTURE ERROR "+error.Message);}}
}
}
