using System;using System.Linq;using System.Collections.Generic;using System.Drawing;using System.Text.RegularExpressions; namespace FT710Local {public enum CwTokenKind {Callsign,Prosign,QCode,Uncertain,Name,Report,MissingMacroField}
public sealed class CwToken {public int Start,Length;public CwTokenKind Kind;}
public static class CwTokens {
    public static readonly Color ReportColor=Color.FromArgb(255,145,120);
    public static bool IsReport(string value){return Regex.IsMatch(value??"",@"^[1-5][1-9N][1-9N]$");}
    public static readonly Color NameColor=Color.FromArgb(167,226,112);
    public static readonly Color CallsignColor=Color.FromArgb(255,194,90),ProsignColor=Color.FromArgb(231,143,255),QCodeColor=Color.FromArgb(71,205,255),UncertainColor=Color.FromArgb(167,175,190);
    static readonly Regex tokens=new Regex(@"\[[^\]]+\]|<(?:AR|AS|BT|SK|KN|KA|SN|SOS|ERR)>|(?<![A-Z0-9/])[A-Z0-9]+(?:/[A-Z0-9]+)*(?![A-Z0-9/])",RegexOptions.Compiled);
    static readonly Regex core=new Regex(@"^(?:[A-Z]{1,2}|[0-9][A-Z])[0-9]{1,4}[A-Z]{1,6}$",RegexOptions.Compiled);
    // Common amateur Q codes. Other Q-prefixed words remain ordinary text.
    static readonly HashSet<string> qcodes=new HashSet<string>(("QRA QRB QRG QRH QRI QRK QRL QRM QRN QRO QRP QRQ QRS QRT QRU QRV QRW QRX QRY QRZ QSA QSB QSD QSK QSL QSM QSN QSO QSP QSR QSS QSU QSV QSW QSX QSY QSZ QTA QTC QTH QTR").Split(' '));
    public static IEnumerable<string> QCodes{get{return qcodes;}}
    public static bool IsCallsign(string token){var parts=token.Split('/');return parts.Length<=3 && parts.All(p=>p.Length>0 && p.Length<=12) && parts.Any(p=>core.IsMatch(p));}
    public static List<CwToken> Names(string text){var result=new List<CwToken>();foreach(Match m in Regex.Matches(text,@"(?<![A-Z0-9/\[<])(?:NAME(?:[ \t]+IS)?|(?:HR[ \t]+)?OP(?:[ \t]+IS)?)[ \t]+(?<name>[A-Z]{2,16})(?![A-Z0-9/\[\]])(?:[ \t]+(?<repeat>\k<name>)(?![A-Z0-9/\[\]]))?")){var first=m.Groups["name"];if(QsoPhrases.Known(first.Value))continue;result.Add(new CwToken{Start=first.Index,Length=first.Length,Kind=CwTokenKind.Name});var repeat=m.Groups["repeat"];if(repeat.Success)result.Add(new CwToken{Start=repeat.Index,Length=repeat.Length,Kind=CwTokenKind.Name});}return result;}
    public static List<CwToken> Scan(string text){var found=new List<CwToken>();foreach(Match m in tokens.Matches(text)){CwTokenKind kind;if(m.Value[0]=='[')kind=CwTokenKind.Uncertain;else if(m.Value[0]=='<')kind=CwTokenKind.Prosign;else if(qcodes.Contains(m.Value))kind=CwTokenKind.QCode;else if(IsReport(m.Value))kind=CwTokenKind.Report;else if(IsCallsign(m.Value))kind=CwTokenKind.Callsign;else continue;found.Add(new CwToken{Start=m.Index,Length=m.Length,Kind=kind});}found.AddRange(Names(text));return found;}
    public static Color ColorFor(CwTokenKind kind){return kind==CwTokenKind.MissingMacroField?Color.Tomato:kind==CwTokenKind.Report?ReportColor:kind==CwTokenKind.Name?NameColor:kind==CwTokenKind.Callsign?CallsignColor:kind==CwTokenKind.Prosign?ProsignColor:kind==CwTokenKind.QCode?QCodeColor:UncertainColor;}}}
