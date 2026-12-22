using System;
namespace FT710Local {
public sealed class RadioState {
    public long A,B;
    public int Meter,Tx,Width=-1,Span=-1,BreakIn=-1;
    public string Mode,Split,Vfo;
}
static class DeviceDiagnostics {
    public static void Write(string file,string message) {
        if(message.StartsWith("ERROR")||message.StartsWith("SYNCHRONIZED")||message.StartsWith("USB CDC"))
            Console.Error.WriteLine(message);
    }
}
}
