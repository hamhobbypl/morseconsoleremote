using System;using System.Globalization;using System.IO;using System.Text.RegularExpressions;
namespace FT710Local {
public sealed class RadioProtocol {
 readonly ICatIo io;readonly RadioProfile profile;
 public RadioProtocol(ICatIo io,RadioProfile profile,byte address){this.io=io;this.profile=profile;}
 string Read(string command,string pattern){string reply=io.Query(command,command.TrimEnd(';'));if(!Regex.IsMatch(reply,pattern))throw new IOException("Invalid CAT response: "+reply);return reply;}
 public int ReadPreamp(){return Read("PA0;",@"^PA0[012];$")[3]-'0';}
 public void SetPreamp(int level){if(level<0||level>2)throw new ArgumentOutOfRangeException("level");if(Transmit()!=0)throw new InvalidOperationException("Preamp change skipped during TX.");io.Write("PA0"+level+";");if(ReadPreamp()!=level)throw new IOException("Radio did not confirm preamp.");}
 public int ReadRigPower(){return Read("PS;",@"^PS[01];$")[2]-'0';}
 public void PowerOffRig(){if(Transmit()!=0)throw new InvalidOperationException("Cannot power off while transmitting.");io.Write("PS0;");}
 public string PowerOnRig(Func<bool> cancelled,Action<int> delay){if(cancelled())throw new OperationCanceledException("Radio power-on cancelled.");io.Write("PS1;");Exception last=null;for(int i=0;i<12;i++){if(cancelled())throw new OperationCanceledException("Radio power-on cancelled.");delay(250);try{if(ReadRigPower()==1)return Identify();}catch(Exception error){last=error;}}throw new IOException("Radio did not confirm power-on. Check DC supply, USB and CAT baud rate.",last);}
 public int ReadMonitorLevel(){int level=int.Parse(Read("ML1;",@"^ML1\d{3};$").Substring(3,3),CultureInfo.InvariantCulture);if(level>100)throw new IOException("Invalid MONI level response.");return level;}
 public void SetMonitorLevel(int level){if(level<0||level>100)throw new ArgumentOutOfRangeException("level");if(Transmit()!=0)throw new InvalidOperationException("MONI level change skipped: radio is transmitting.");io.Write("ML1"+level.ToString("D3",CultureInfo.InvariantCulture)+";");if(ReadMonitorLevel()!=level)throw new IOException("Radio did not confirm MONI level.");}
 public int ReadPower(){int watts=int.Parse(Read("PC;",@"^PC\d{3};$").Substring(2,3),CultureInfo.InvariantCulture);if(watts<5||watts>100)throw new IOException("Invalid RF power response.");return watts;}
 public void SetPower(int watts){if(watts<5||watts>100)throw new ArgumentOutOfRangeException("watts");if(Transmit()!=0)throw new InvalidOperationException("Power change skipped: radio is transmitting.");io.Write("PC"+watts.ToString("D3",CultureInfo.InvariantCulture)+";");if(ReadPower()!=watts)throw new IOException("Radio did not confirm RF power.");}
 public int ReadSplit(){return Read("ST;",@"^ST[01];$")[2]-48;}
 public void SetSplit(bool enabled){if(Transmit()!=0)throw new InvalidOperationException("Wait for RX before changing SPLIT.");io.Write(enabled?"ST1;":"ST0;");if(ReadSplit()!=(enabled?1:0))throw new IOException("Radio did not confirm SPLIT.");}
 public int ReadBreakIn(){return Read("BI;",@"^BI[01];$")[2]-48;}public void SetBreakIn(bool enabled){if(Transmit()!=0)throw new InvalidOperationException("BK-IN change skipped: radio is transmitting.");io.Write(enabled?"BI1;":"BI0;");if(ReadBreakIn()!=(enabled?1:0))throw new IOException("Radio did not confirm BK-IN.");}
 public int ReadKeyerSpeed(){int wpm=int.Parse(Read("KS;",@"^KS\d{3};$").Substring(2,3),CultureInfo.InvariantCulture);if(wpm<4||wpm>60)throw new IOException("Invalid radio keyer speed.");return wpm;}
 public void SetKeyerSpeed(int wpm){if(wpm<4||wpm>60)throw new ArgumentOutOfRangeException("wpm");if(Transmit()!=0)throw new InvalidOperationException("Keyer speed change skipped: radio is transmitting.");string command="KS"+wpm.ToString("D3",CultureInfo.InvariantCulture)+";";io.Write(command);if(Read("KS;",@"^KS\d{3};$")!=command)throw new IOException("Radio did not confirm keyer speed.");}
 public static bool IsSupportedId(string id){return id=="0800"||id=="0761";}
 public static bool IsVfoReadableId(string id){return IsSupportedId(id)||id=="0840";}
 public string Identify(){string reply=io.Query("ID;","ID");string id=!string.IsNullOrEmpty(reply)&&reply.Length==7&&reply.StartsWith("ID",StringComparison.Ordinal)&&reply[6]==';'?reply.Substring(2,4):null;if(!IsVfoReadableId(id))throw new IOException("MorseCONSOLE supports radio IDs 0800 and 0761; VFO reads are also available for 0840; radio reports "+reply);return id;}
 public int Transmit(){return int.Parse(Read("TX;",@"^TX[012];$").Substring(2,1));}
 public long Frequency(string vfo){if(vfo!="FA" && vfo!="FB")throw new ArgumentException("Invalid VFO.");return long.Parse(Read(vfo+";","^"+vfo+@"\d{9};$").Substring(2,9));}
 public int ReadScopeMode(){string reply=Read("SS06;",@"^SS06[0-9A]0000;$");int mode=reply[4]=='A'?10:reply[4]-'0';if(mode==5||mode==8)throw new IOException("Unsupported scope mode.");return mode;}
 public void SetScopeMode(int mode){if(mode<0||mode>2)throw new ArgumentOutOfRangeException("mode");if(Transmit()!=0)throw new InvalidOperationException("Wait for RX to change scope mode.");int previous=ReadScopeMode();int code=previous<=2?mode:(previous%3==0?3:4)+mode*3;string command="SS06"+(code==10?"A":code.ToString())+"0000;";io.Write(command);if(ReadScopeMode()!=code)throw new IOException("Radio did not confirm scope mode.");}
 public int ReadSpan(){return Read("SS05;",@"^SS05[0-9]0000;$")[4]-'0';}
 public RadioState SnapshotVfo(){return new RadioState{Tx=-1,A=Frequency("FA"),B=Frequency("FB"),Vfo=Read("VS;",@"^VS[01];$").Substring(2,1)};}
 public RadioState Snapshot(){var s=new RadioState{Tx=Transmit(),A=Frequency("FA"),B=Frequency("FB")};s.Mode=Read("MD0;",@"^MD0[0-9A-Z];$").Substring(3,1);s.Meter=s.Tx==0?int.Parse(Read("SM0;",@"^SM0\d{3};$").Substring(3,3)):0;s.Split=Read("ST;",@"^ST[01];$").Substring(2,1);s.Vfo=Read("VS;",@"^VS[01];$").Substring(2,1);s.Width=(s.Mode=="3" || s.Mode=="7")?ReadWidth():-1;s.Span=ReadSpan();return s;}
 public static int[] Widths(RadioProfile p){return new[]{50,100,150,200,250,300,350,400,450,500,600,800,1200,1400,1700,2000,2400,3000,3200,3500,4000};}
 public int ReadWidth(){int index=int.Parse(Read("SH0;",@"^SH00\d{2};$").Substring(4,2))-1;if(index==-1)return 0;var widths=Widths(profile);if(index<0 || index>=widths.Length)throw new IOException("Invalid CW filter width.");return widths[index];}
 public void SetSpan(int index){if(index<0 || index>9)throw new ArgumentException("Invalid 710 scope span.");if(Transmit()!=0)throw new InvalidOperationException("SPAN change skipped during TX.");io.Write("SS05"+index+"0000;");if(ReadSpan()!=index)throw new InvalidOperationException("Radio did not confirm SPAN.");}
 public void SetWidth(int hz){int index=Array.IndexOf(Widths(profile),hz);if(index<0)throw new ArgumentException("Unsupported CW filter width.");if(Transmit()!=0)throw new InvalidOperationException("Filter change skipped: radio is transmitting.");string mode=Read("MD0;",@"^MD0[0-9A-Z];$").Substring(3,1);if(mode!="3" && mode!="7")throw new InvalidOperationException("Select CW mode before changing its filter.");io.Write("SH00"+(index+1).ToString("D2")+";");}
 public void SetFrequency(string vfo,long hz){profile.Validate(hz);if(vfo!="FA" && vfo!="FB")throw new ArgumentException("Invalid VFO.");if(Transmit()!=0)throw new InvalidOperationException("Tuning skipped: the radio is transmitting.");io.Write(vfo+hz.ToString("D9",CultureInfo.InvariantCulture)+";");}
 public void SelectVfo(bool a){if(Transmit()!=0)throw new InvalidOperationException("VFO change skipped: radio is transmitting.");string expected=a?"VS0;":"VS1;";io.Write(expected);if(Read("VS;",@"^VS[01];$")!=expected)throw new InvalidOperationException("Radio did not confirm VFO selection.");}
 public void SetMode(string mode){if(mode!="3" && mode!="7")throw new ArgumentException("Only CW and reverse CW are supported.");if(Transmit()!=0)throw new InvalidOperationException("Mode change skipped: the radio is transmitting.");io.Write("MD0"+mode+";");}
}
}




