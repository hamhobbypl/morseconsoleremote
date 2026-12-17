using System;
using System.IO.Ports;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;

namespace FT710Local {
public interface ICatIo {string Query(string command,string prefix);void Write(string command);}
public sealed class Cat : IDisposable, ICatIo {
    readonly object gate = new object();
    SerialPort port;
    string pending = "";
    public Action<string> Log;
    public bool IsOpen { get { return port != null && port.IsOpen; } }
    public int Rate { get; private set; }
    public void Open(string name, int baud, int stopBits) {
        Dispose();
        port = new SerialPort(name, baud, Parity.None, 8, stopBits == 2 ? StopBits.Two : StopBits.One);
        port.Handshake = Handshake.None; port.DtrEnable = false; port.RtsEnable = false;
        port.ReadTimeout = 100; port.WriteTimeout = 400; port.Encoding = Encoding.ASCII;
        try { port.Open(); Rate = baud; Thread.Sleep(100); port.DiscardInBuffer(); pending = ""; }
        catch { Dispose(); throw; }
    }
    public string Query(string command, string prefix) {
        lock(gate) {
            Write(command);
            var timer = Stopwatch.StartNew();bool rejected=false;
            while(timer.ElapsedMilliseconds < 800) {
                int pos;
                while((pos = pending.IndexOf(';')) >= 0) {
                    string frame = pending.Substring(0, pos + 1).Trim(); pending = pending.Substring(pos + 1);
                    if(Log != null) Log("< " + frame);
                    if(frame.StartsWith(prefix, StringComparison.Ordinal)) {if(rejected)throw new InvalidOperationException("Radio rejected command before/during " + command);return frame;}
                    // A setter's error can arrive before this query's reply.
                    // Consume that reply too, so it cannot satisfy a later query.
                    if(frame == "?;") rejected=true;
                }
                try { pending += port.ReadExisting(); } catch { throw; }
                if(pending.Length > 8192) pending = "";
                Thread.Sleep(8);
            }
            if(rejected)throw new InvalidOperationException("Radio rejected command before/during " + command);
            throw new TimeoutException("No response to " + command + " (" + Rate + " b/s).");
        }
    }
    public void Write(string command) {
        lock(gate) {
            if(!IsOpen) throw new InvalidOperationException("CAT is not connected.");
            if(Log != null) Log("> " + command);
            port.Write(command);
        }
    }
    public static long ParseMHz(string value) {
        decimal mhz;
        if(!Decimal.TryParse(value.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out mhz))
            throw new ArgumentException("Enter a frequency in MHz, e.g. 14.250000.");
        decimal hz = mhz * 1000000m;
        if(hz < 30000 || hz > 75000000 || hz != Decimal.Truncate(hz))
            throw new ArgumentException("Receive range: 0.030000–75.000000 MHz; resolution 1 Hz.");
        return (long)hz;
    }
    public static string FrequencyCommand(string vfo, long hz) {
        if(vfo != "FA" && vfo != "FB") throw new ArgumentException("Invalid VFO.");
        if(hz < 30000 || hz > 75000000) throw new ArgumentOutOfRangeException("hz");
        return vfo + hz.ToString("D9", CultureInfo.InvariantCulture) + ";";
    }
    public void Dispose() { lock(gate) { if(port != null) { try { port.Dispose(); } finally { port = null; pending = ""; } } } }
}
}

