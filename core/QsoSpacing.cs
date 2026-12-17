using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
namespace FT710Local {
// Correct spaces, never characters. The decoder retains its original stream,
// so later input can undo a provisional interpretation without losing evidence.
public static class QsoSpacing {
    static readonly Regex pieces=new Regex(@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+|[ \t]+|[\s\S]",RegexOptions.Compiled);
    static readonly Regex atom=new Regex(@"^[A-Z0-9]+$",RegexOptions.Compiled);
    static readonly Regex report=new Regex(@"^[1-5][1-9N][1-9N]",RegexOptions.Compiled);
    static readonly string[] fields={"NAME","QTH","RIG","PWR","ANT","TEMP","WX"};
    static readonly string[] bridges={"THANKS","TNX","TKS","PSE","PLS","FER","FOR","YOUR","MY","UR","DE","DX","TEST","ES","AND","IS","AGN","TU"};
    static bool Protected(string s){return s.Length==0 || s[0]=='[' || s[0]=='<' || s.Contains("/") || CwTokens.IsCallsign(s);}
    static bool Code(string s){return s.Length==3 && s[0]=='Q' && QsoPhrases.Known(s);}
    static bool Field(string s){return fields.Contains(s);}
    static bool Strong(string s){return s.StartsWith("CQ",StringComparison.Ordinal) || s.StartsWith("RST",StringComparison.Ordinal) || (s.Length>=3 && Code(s.Substring(0,3))) || fields.Any(f=>s.StartsWith(f,StringComparison.Ordinal)) || report.IsMatch(s);}
    static bool AllKnown(string s){return s.Split(' ').All(p=>QsoPhrases.Known(p) || p=="E");}
    public static string Split(string word){
        if(Protected(word) || word.Length>64 || QsoPhrases.Known(word))return word;
        // Two calls separated by DE provide stronger evidence than a guessed
        // suffix boundary in an isolated callsign. Keep long/ambiguous calls intact.
        var exchange=Regex.Match(word,@"^([A-Z]{1,2}[0-9]{1,4}[A-Z]{1,3})DE([A-Z]{1,2}[0-9]{1,4}[A-Z]{1,3})(KN|K|TU|73|44|88)?$");
        if(exchange.Success)return exchange.Groups[1].Value+" DE "+exchange.Groups[2].Value+(exchange.Groups[3].Success?" "+exchange.Groups[3].Value:"");
        foreach(string closing in new[]{"73","44","88"})if(word.StartsWith(closing,StringComparison.Ordinal)){
            string rest=word.Substring(2),corrected=Split(rest);
            if(CwTokens.IsCallsign(rest) || QsoPhrases.Known(rest) || corrected!=rest)return closing+" "+corrected;
        }
        // Bare numbers may be serials. Only split a repeated report or a
        // report followed by the conventional closing 73/88 without context.
        if(Regex.IsMatch(word,@"^\d+$") && !Regex.IsMatch(word,@"^([1-5][1-9][1-9])\1+$|^[1-5][1-9][1-9](?:73|88)$"))return word;
        string exact=QsoPhrases.DictionarySplit(word);if(exact!=word)return exact;
        // Field contents are free text, not a dictionary. Preserve names/places
        // such as ANTON, RIGA, FIRST and CQ-bearing words within that value.
        foreach(string label in fields)if(word.Length>label.Length && word.StartsWith(label,StringComparison.Ordinal)){
            string value=word.Substring(label.Length);int next=-1;
            foreach(string end in fields.Concat(new[]{"RST","CQ"})){int at=value.IndexOf(end,1,StringComparison.Ordinal);if(at>0 && (next<0 || at<next))next=at;}
            return label+" "+(next<0?value:value.Substring(0,next)+" "+Split(value.Substring(next)));
        }
        int boundary=word.StartsWith("CQ",StringComparison.Ordinal)?2:word.StartsWith("RST",StringComparison.Ordinal)?3:word.Length>=3 && Code(word.Substring(0,3))?3:report.IsMatch(word)?3:0;
        if(boundary>0 && word.Length>boundary)return word.Substring(0,boundary)+" "+Split(word.Substring(boundary));
        foreach(string start in bridges)if(word.Length>start.Length && word.StartsWith(start,StringComparison.Ordinal)){
            string rest=word.Substring(start.Length);
            string corrected=Split(rest);if(Strong(rest) || CwTokens.IsCallsign(rest) || corrected!=rest)return start+" "+corrected;
        }
        // A report or Q code can also terminate a word whose leading part is
        // unknown. Do not interpret RST inside ordinary words such as FIRST.
        for(int at=1;at<word.Length;at++){
            string rest=word.Substring(at);
            if((rest=="73" || rest=="44" || rest=="88") && (CwTokens.IsCallsign(word.Substring(0,at)) || QsoPhrases.Known(word.Substring(0,at))))return word.Substring(0,at)+" "+rest;
            if(rest=="CQ" || Code(rest) || (rest.Length==3 && report.IsMatch(rest)))return word.Substring(0,at)+" "+rest;
        }
        return word;
    }
    public static string Format(string text){
        if(String.IsNullOrEmpty(text))return text;
        var parts=pieces.Matches(text).Cast<Match>().Select(m=>m.Value).ToList();var output=new StringBuilder(text.Length+32);bool fieldValue=false;
        for(int i=0;i<parts.Count;i++){
            string current=parts[i];
            if(!atom.IsMatch(current) || Protected(current)){output.Append(current);if(current.Contains("\n") || current.Contains("\r") || Protected(current))fieldValue=false;continue;}
            // Join at most four fragments, never across newline, punctuation,
            // callsign, slash, prosign or uncertain estimate. Existing complete
            // words remain boundaries unless a fragment needs repairing.
            string joined=current,best=null;int end=i;bool broken=!QsoPhrases.Known(current);
            if(!fieldValue && !Field(current))for(int j=i+2;j<parts.Count && j<=i+6;j+=2){
                if(!Regex.IsMatch(parts[j-1],@"^[ \t]+$") || !atom.IsMatch(parts[j]) || Protected(parts[j]))break;
                if(Field(parts[j]))break;
                joined+=parts[j];if(joined.Length>32)break;broken=broken || !QsoPhrases.Known(parts[j]);if(!broken)continue;
                string candidate=Split(joined);
                if(!AllKnown(candidate))continue;
                if(broken && (candidate!=joined || QsoPhrases.Known(joined))){best=candidate;end=j;}
            }
            string formatted=best??(fieldValue && !QsoPhrases.Known(current) && !Strong(current)?current:Split(current));
            // A standalone NAME/QTH is followed by an opaque value. Even when
            // that value starts ANT/RIG/CQ it can be a name/place, e.g. ANTON.
            if(fieldValue && best==null && !QsoPhrases.Known(current))formatted=current;
            output.Append(formatted);i=end;
            string last=formatted.Split(' ').Last();fieldValue=Field(last);
        }
        return output.ToString();
    }
}
}
