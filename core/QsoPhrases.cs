using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace FT710Local {
// Display-only repair of damaged report boundaries and repeated sign-offs.
// Preserve decoded letters; uncertain readings never become confirmed facts.
public static class CwReadability {
    static readonly Regex repeated=new Regex(@"([A-Z0-9/]{3,}?)\1+",RegexOptions.Compiled);
    static string SeparateRepeats(string text){
        return Regex.Replace(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+",token=>{
            if(token.Value[0]=='[' || token.Value[0]=='<')return token.Value;
            return repeated.Replace(token.Value,m=>{
                string unit=m.Groups[1].Value;
                var copies=new string[m.Length/unit.Length];
                for(int i=0;i<copies.Length;i++)copies[i]=unit;
                return String.Join(" ",copies);
            });
        });
    }
    // Repair only exact duplicated values after an explicit field label.
    // Spaces may be wrong; letters remain unchanged. Never cross a line or punctuation.
    static string RepairRepeatedFields(string text){
        return Regex.Replace(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|(?<![A-Z0-9/])(?:NAME|QTH|RST|OP|HR)[A-Z0-9 \t]*",m=>{
            if(m.Value[0]=='[' || m.Value[0]=='<')return m.Value;
            var label=Regex.Match(m.Value,@"^(NAME|QTH|RST|OP|HR)").Value;
            bool report=label=="RST";var compact=new System.Text.StringBuilder();int bestEnd=-1;string best=null;
            for(int i=label.Length;i<m.Value.Length && compact.Length<40;i++){
                char c=m.Value[i];if(c==' ' || c=='\t')continue;
                if(report ? !(c>='1' && c<='9' || c=='N') : !(c>='A' && c<='Z'))break;
                compact.Append(c);int n=compact.Length;
                if(n%2!=0 || (report?n!=6:n<4))continue;
                string value=compact.ToString(),half=value.Substring(0,n/2);
                if(value.Substring(n/2)!=half || (report && !Regex.IsMatch(half,@"^[1-5][1-9N][1-9N]$")))continue;
                // Require an actual end boundary: do not cut a repeated prefix out of a longer name.
                if(i+1<m.Value.Length && m.Value[i+1]!=' ' && m.Value[i+1]!='\t')continue;
                if(!report && QsoPhrases.Known(half))continue;
                best=half;bestEnd=i+1;
            }
            return best==null?label+RepairRepeatedFields(m.Value.Substring(label.Length)):label+" "+best+" "+best+RepairRepeatedFields(m.Value.Substring(bestEnd));
        });
    }
    // Space recovered fragments without promoting their letters to certain text.
    static string RequiredSpaces(string text){return Regex.Replace(text,@"5NN|TEST",m=>" "+m.Value+" ");}
    static string SpaceRecovered(string text){return Regex.Replace(text,@"(?:[A-Z0-9]+|\[[A-Z0-9]+\])+",m=>{
        if(!m.Value.Contains("["))return m.Value;
        var plain=new System.Text.StringBuilder();var uncertain=new List<bool>();bool inside=false;
        foreach(char c in m.Value){if(c=='['){inside=true;continue;}if(c==']'){inside=false;continue;}plain.Append(c);uncertain.Add(inside);}
        string original=plain.ToString(),split=QsoPhrases.Format(original);
        if(split.Replace(" ","")!=original)return m.Value;
        var output=new System.Text.StringBuilder();int at=0;bool open=false;
        foreach(char c in split){bool marked=c!=' ' && uncertain[at];if(open && !marked){output.Append(']');open=false;}if(marked && !open){output.Append('[');open=true;}output.Append(c);if(c!=' ')at++;}
        if(open)output.Append(']');return output.ToString();
    });}
    // Two calls around DE provide context for a prefix/suffix split, without guessing letters.
    static string RepairRepeatedCalls(string text){
        // Only whitespace is repaired, supported by an exact repeated callsign.
        var known=new HashSet<string>();var matches=Regex.Matches(text,@"(?<![A-Z0-9/\[<])[A-Z0-9/]+(?![A-Z0-9/\]>])");
        var edits=new List<Tuple<int,int,string>>();int consumed=-1;
        for(int i=0;i<matches.Count;i++){
            if(matches[i].Index<consumed)continue;bool de=matches[i].Value.StartsWith("DE") && !CwTokens.IsCallsign(matches[i].Value);string joined="";bool done=false;
            for(int j=i;j<matches.Count && j<i+12 && !done;j++){
                if(j>i && !Regex.IsMatch(text.Substring(matches[j-1].Index+matches[j-1].Length,matches[j].Index-matches[j-1].Index-matches[j-1].Length),@"^[ \t]+$"))break;
                joined+=(j==i && de)?matches[j].Value.Substring(2):matches[j].Value;if(joined.Length>24)break;
                if(j==i || joined.Length%2!=0)continue;string call=joined.Substring(0,joined.Length/2);
                if(call.Length<4 || !CwTokens.IsCallsign(call) || joined.Substring(call.Length)!=call)continue;
                known.Add(call);int end=matches[j].Index+matches[j].Length;edits.Add(Tuple.Create(matches[i].Index,end-matches[i].Index,(de?"DE ":"")+call+" "+call));consumed=end;done=true;
            }
        }
        for(int i=edits.Count-1;i>=0;i--){var e=edits[i];text=text.Remove(e.Item1,e.Item2).Insert(e.Item1,e.Item3);}
        foreach(string call in known){string pattern=String.Join(@"[ \t]*",call.Select(c=>Regex.Escape(c.ToString())).ToArray());text=Regex.Replace(text,@"(?<![A-Z0-9/\[<])"+pattern+@"(?![A-Z0-9/\]>])",call);}
        return text;
    }
    static string RepairExchangeCalls(string text){
        return Regex.Replace(text,@"(?<![A-Z0-9/\[\]])(?<left>[A-Z]{1,2}[0-9]{1,4}[ \t]+[A-Z]{2,6}|[A-Z]{1,2}[0-9]{1,4}[A-Z]{1,6})[ \t]+DE[ \t]+(?<right>[A-Z]{1,2}[ \t]+[0-9]{1,4}[A-Z]{1,6}|[A-Z]{1,2}[0-9]{1,4}[A-Z]{1,6})(?![A-Z0-9/\[\]])",m=>{
            string left=Regex.Replace(m.Groups["left"].Value,@"[ \t]+", ""),right=Regex.Replace(m.Groups["right"].Value,@"[ \t]+", "");
            string[] fragments=m.Groups["left"].Value.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            if(fragments.Length>1 && QsoPhrases.Known(fragments[1]))return m.Value;
            return CwTokens.IsCallsign(left) && CwTokens.IsCallsign(right)?left+" DE "+right:m.Value;
        });
    }
    static string RepairCallAfterDe(string text){
        var parts=Regex.Matches(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+");
        var known=new HashSet<string>();var output=new System.Text.StringBuilder();int copied=0;
        for(int i=0;i<parts.Count;i++){
            var current=parts[i];if(CwTokens.IsCallsign(current.Value))known.Add(current.Value);
            if(current.Value!="DE" || i+2>=parts.Count)continue;
            string joined="",best=null;int last=-1,end=current.Index+current.Length;
            for(int j=i+1;j<parts.Count && j<=i+6;j++){
                var next=parts[j];if(!Regex.IsMatch(text.Substring(end,next.Index-end),@"^[ \t]+$") || !Regex.IsMatch(next.Value,@"^[A-Z0-9/]+$"))break;
                joined+=next.Value;end=next.Index+next.Length;if(joined.Length>20)break;
                if(j>i+1 && known.Contains(joined)){best=joined;last=j;}
            }
            if(best==null)continue;int start=parts[i+1].Index;
            output.Append(text.Substring(copied,start-copied));output.Append(best);copied=parts[last].Index+parts[last].Length;i=last;
        }
        output.Append(text.Substring(copied));return output.ToString();
    }
    static string RepairCqCall(string text){
        return Regex.Replace(text,@"(?<![A-Z0-9/])(?<lead>DE[ \t]+)(?<body>(?:(?!K(?:N)?\b)[A-Z0-9]+[ \t]+){2,12}?)(?<end>KN|K)(?![A-Z0-9/])",m=>{
            string joined=Regex.Replace(m.Groups["body"].Value,@"[ \t]+","");
            if(joined.Length%2!=0)return m.Value;string call=joined.Substring(0,joined.Length/2);
            if(call.Length<4 || call.Length>12 || joined.Substring(call.Length)!=call || !CwTokens.IsCallsign(call))return m.Value;
            return m.Groups["lead"].Value+call+" "+call+" "+m.Groups["end"].Value;
        });
    }
    static string RepairCqNeighbour(string raw){
        // Use the original neighbouring CQ as evidence; repaired tokens never
        // become new anchors and cannot propagate through a chain of CGT.
        var words=Regex.Matches(raw,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+|[^A-Z0-9/\[<]+");
        var edits=new HashSet<int>();
        for(int i=0;i<words.Count;i++){if(words[i].Value!="CGT")continue;
            foreach(int direction in new[]{-1,1}){int neighbour=i+direction*2,separator=i+direction;if(neighbour>=0&&neighbour<words.Count&&Regex.IsMatch(words[separator].Value,@"^[ \t]+$")&&words[neighbour].Value=="CQ")edits.Add(i);}
        }
        var result=new System.Text.StringBuilder();for(int i=0;i<words.Count;i++)result.Append(edits.Contains(i)?"[CQ]":words[i].Value);return result.ToString();
    }
    static string RepairNameIntroduction(string raw){return Regex.Replace(raw,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|(?<![A-Z0-9/])MY[ \t]*(?<label>NAME|NAWE)[ \t]*IS[ \t]*(?<body>[A-Z0-9 \t]{1,100})",m=>{
        if(!m.Groups["body"].Success)return m.Value;
        string body=m.Groups["body"].Value;var letters=new System.Text.StringBuilder();var positions=new List<int>();
        for(int i=0;i<body.Length&&letters.Length<48;i++){char c=body[i];if(c==' '||c=='\t')continue;if(c<'A'||c>'Z')break;letters.Append(c);positions.Add(i);}
        string compact=letters.ToString(),name=null;int consumed=0;
        for(int length=2;length<=16&&length*2<=compact.Length;length++){string candidate=compact.Substring(0,length);if(QsoPhrases.Known(candidate)||compact.Substring(length,length)!=candidate)continue;int end=positions[length*2-1]+1;string rest=body.Substring(end);if(rest.Length>0&&!Char.IsWhiteSpace(rest[0])&&!rest.StartsWith("ES",StringComparison.Ordinal))continue;name=candidate;consumed=end;break;}
        if(name==null)return m.Value;
        var names=new List<string>{name,name};string tail=body.Substring(consumed);
        string pattern="^[ \\t]*"+String.Join(@"[ \t]*",name.Select(c=>Regex.Escape(c.ToString())).ToArray())+@"(?=[ \t]|$|ES)";
        for(int i=0;i<4;i++){var repeat=Regex.Match(tail,pattern);if(!repeat.Success)break;names.Add(name);tail=tail.Substring(repeat.Length);}
        tail=tail.TrimStart(' ','\t');if(tail.StartsWith("ES",StringComparison.Ordinal)&&tail.Length>2&&!Char.IsWhiteSpace(tail[2]))tail="ES "+tail.Substring(2);
        return "MY "+(m.Groups["label"].Value=="NAME"?"NAME":"[NAME]")+" IS "+String.Join(" ",names.ToArray())+(tail.Length>0?" "+tail:"");
    });}
    static string RepairOperatorNames(string raw){
        // Exact repetition identifies the name even when HR/OP and ES are glued to it.
        string text=Regex.Replace(raw,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|(?<![A-Z0-9/])(?<label>HR[ \t]*OP|NAME|OP)(?<is>[ \t]*IS)?[ \t]*(?<name>[A-Z]{2,16})[ \t]+\k<name>(?=[ \t\r\n.,?=]|$|ES|PWR|QTH|RST|RIG|ANT|WX|BK|KN)",m=>{
            if(!m.Groups["name"].Success||QsoPhrases.Known(m.Groups["name"].Value))return m.Value;
            string label=m.Groups["label"].Value.StartsWith("HR",StringComparison.Ordinal)?"HR OP":m.Groups["label"].Value;
            return label+(m.Groups["is"].Success?" IS":"")+" "+m.Groups["name"].Value+" "+m.Groups["name"].Value+(m.Index+m.Length<raw.Length&&!Char.IsWhiteSpace(raw[m.Index+m.Length])?" ":"");
        });
        return Regex.Replace(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|(?<![A-Z0-9/])(?<label>HROP)(?<is>IS)?(?<name>[A-Z]{2,16})(?=[ \t\r\n.,?=]|$)",m=>m.Groups["name"].Success&&!QsoPhrases.Known(m.Groups["name"].Value)?"HR OP"+(m.Groups["is"].Success?" IS":"")+" "+m.Groups["name"].Value:m.Value);
    }
    static string RepairUncertainHw(string raw){
        raw=Regex.Replace(raw,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|(?<![A-Z0-9/])SW\?(?![A-Z0-9/])",m=>m.Value=="SW?"?"[HW]?":m.Value);
        return Regex.Replace(raw,@"<[^>]*(?:>|$)|(?<![A-Z0-9/\[<])(?:\[HWI7\]|HW(?:\[I7\]|\[I\](?:\[7\]|7)|I\[7\]))(?![A-Z0-9/\]])",m=>m.Value.StartsWith("<",StringComparison.Ordinal)?m.Value:m.Value[0]=='['?"[HW?]":"HW?");}
    public static string Format(string raw){return Format(raw,null);}
    public static string Format(string raw,QsoCallMemory memory){
        if(String.IsNullOrEmpty(raw))return raw;
        raw=Regex.Replace(raw,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|(?<![A-Z0-9/])NAGIS(?![A-Z0-9/])",m=>m.Value=="NAGIS"?"[NAME] IS":m.Value);
        string text=Regex.Replace(RepairRepeatedFields(RepairCallAfterDe(RepairExchangeCalls(RepairRepeatedCalls(RepairCqCall(RepairOperatorNames(RepairNameIntroduction(RepairCqNeighbour(RepairUncertainHw(raw))))))))),@"^\]+(?=\[)","");
        text=Regex.Replace(text,@"\[(?<extra>[A-Z]{0,2})(?<five>5)\](?<end>NN|99)(?![A-Z0-9/])",m=>(m.Groups["extra"].Length>0?"["+m.Groups["extra"].Value+"] ":"")+"[5"+m.Groups["end"].Value+"]");
        text=Regex.Replace(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|(?<![A-Z0-9/])(?<closing>(?:TU|U)?(?:73|44|88)(?:X?EE)+)(?![A-Z0-9/])",m=>{
            if(!m.Groups["closing"].Success)return m.Value;
            string word=m.Value;bool uncertainCall=CwTokens.IsCallsign(word);
            if(uncertainCall){
                string before=text.Substring(Math.Max(0,m.Index-90),Math.Min(90,m.Index));
                string after=text.Substring(m.Index+m.Length,Math.Min(40,text.Length-m.Index-m.Length));
                // U73XEE also looks like a callsign: reinterpret only after a
                // report and immediately before another explicit sign-off.
                if(!Regex.IsMatch(before,@"(?:5NN|599)\]?\s*$") || !Regex.IsMatch(after,@"^\s+(?:73|44|88)(?:X?EE)+(?:\s|$)"))return word;
            }
            var pieces=Regex.Matches(word,@"TU|U|73|44|88|X|E");var parts=new System.Collections.Generic.List<string>();
            foreach(Match part in pieces)parts.Add(!uncertainCall && part.Value=="X"?"[X]":part.Value);
            string result=String.Join(" ",parts);return uncertainCall?"["+result+"]":result;
        });
        text=Regex.Replace(text,@"\b(UR|RST)([1-5][1-9N][1-9N])(BK|TU|KN|K)?\b",m=>m.Groups[1].Value+" "+m.Groups[2].Value+(m.Groups[3].Success?" "+m.Groups[3].Value:""));
        text=SeparateRepeats((memory??new QsoCallMemory()).Format(QsoPhrases.Format(SeparateRepeats(text)),raw));
        // Reports remain explicit boundaries even inside call-like fragments.
        // Apply last so dictionary joining cannot swallow these spaces again.
        text=Regex.Replace(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+",m=>{
            if(m.Value[0]=='[' || m.Value[0]=='<')return m.Value;
            string word=RequiredSpaces(m.Value);if(!CwTokens.IsCallsign(m.Value) && !m.Value.Contains("/") && !Regex.IsMatch(m.Value,@"^\d{4,}$"))word=Regex.Replace(word,@"[1-5][1-9N][1-9N]",part=>" "+part.Value+" ");return Regex.Replace(word,@" +"," ").Trim();
        });
        text=Regex.Replace(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+",m=>{
            string word=m.Value;if(word[0]=='[' || word[0]=='<')return word;
            int at=word.IndexOf("CQDE",StringComparison.Ordinal);if(at<0)return word;
            string call=word.Substring(at+4);if(!CwTokens.IsCallsign(call))return word;
            string prefix=word.Substring(0,at);if(prefix.Contains("/"))return word;
            return (prefix.Length==0?"":QsoPhrases.Format(prefix)+" ")+"CQ DE "+call;
        });
        text=AdjacentCallRepair.Format(QsoBoundaries.Format(QsoPhraseRepair.Format(SpaceRecovered(text))));
        text=Regex.Replace(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|(?<![A-Z0-9/])(?<call>[A-Z0-9/]+)[ \t]+\k<call>(?<word>PSE|CIAO)(?![A-Z0-9/])",m=>
            m.Groups["call"].Success&&CwTokens.IsCallsign(m.Groups["call"].Value)
                ?m.Value.Insert(m.Length-m.Groups["word"].Length," "):m.Value);
        return Regex.Replace(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+",m=>{
            string word=m.Value;
            if((!word.Contains("PSE")&&!word.Contains("CIAO"))||word[0]=='['||word[0]=='<'||word.Contains("/")||CwTokens.IsCallsign(word))return word;
            string spaced=Regex.Replace(Regex.Replace(word,@"PSE|CIAO"," $0 "),@" +"," ");
            int end=m.Index+m.Length;
            if(m.Index==0||Char.IsWhiteSpace(text[m.Index-1]))spaced=spaced.TrimStart(' ');
            if(end==text.Length||Char.IsWhiteSpace(text[end]))spaced=spaced.TrimEnd(' ');
            return spaced;
        });
    }
}
// Local, conservative phrase templates. A repair needs an exact contextual
// anchor, one unknown word and exactly one changed/inserted/deleted character.
public static class QsoBoundaries {
    static readonly Regex strong=new Regex(String.Join("|",new[]{"VERTICAL","CLOUDY","NICE","HPE","YAGI","DIPOLE","ANT","CFM","FER","QSO","AGN","FOR","PSE","TEMP","BEST","CQ","NAME","PWR","RST","RPT","CALL","TNX"}.Concat(CwTokens.QCodes).Distinct().OrderByDescending(x=>x.Length).ThenBy(x=>x).ToArray()),RegexOptions.Compiled);
    static readonly Regex shortWords=new Regex(@"WX|DX|KN|DE|TU|CU|UR|GL|BK",RegexOptions.Compiled);
    public static string Format(string text){
        var seen=new HashSet<string>();
        string result=Regex.Replace(text,@"<(?:AR|AS|BT|SK|KN|KA|SN|SOS|ERR)>|(?:[A-Z0-9/]+|\[[A-Z0-9/ ]+\])+",m=>{
            if(m.Value[0]=='<')return " "+m.Value+" ";
            var plain=new System.Text.StringBuilder();var flags=new List<bool>();bool recovered=false;
            foreach(char c in m.Value){if(c=='['){recovered=true;continue;}if(c==']'){recovered=false;continue;}plain.Append(c);flags.Add(recovered);}
            string original=plain.ToString();string split=original;
            foreach(string suffix in new[]{"KN","DE","K"})if(original.EndsWith(suffix,StringComparison.Ordinal) && seen.Contains(original.Substring(0,original.Length-suffix.Length))){split=original.Substring(0,original.Length-suffix.Length)+" "+suffix;break;}
            if(CwTokens.IsCallsign(original) && !m.Value.Contains("[")){seen.Add(original);if(split==original)return m.Value;}
            split=strong.Replace(split,hit=>" "+hit.Value+" ");
            split=Regex.Replace(split,@"[A-Z0-9/]+",piece=>{
                string word=piece.Value;
                if(CwTokens.IsCallsign(word) || word.Contains("/") || QsoPhrases.Known(word))return word;
                // Strip prefixes only when the remainder independently matches a call.
                foreach(string prefix in new[]{"WX","DX","KN","DE","TU","CU","UR","GL","BK"})if(word.StartsWith(prefix,StringComparison.Ordinal) && CwTokens.IsCallsign(word.Substring(prefix.Length)))return prefix+" "+word.Substring(prefix.Length);
                // Never carve a short abbreviation out of an unknown word (KNOW, OUTSIDE).
                // Require the entire token to consist of at least two QSO abbreviations.
                return Regex.IsMatch(word,@"^(?:WX|DX|KN|DE|TU|CU|UR|GL|BK){2,}$")?shortWords.Replace(word,hit=>" "+hit.Value+" "):word;
            });
            split=Regex.Replace(split,@" +"," ").Trim();if(split==original)return m.Value;
            if(split.Replace(" ","")!=original.Replace(" ",""))return m.Value;
            var output=new System.Text.StringBuilder();int at=0;bool open=false;
            foreach(char c in split){if(c!=' ')while(at<original.Length && original[at]==' ')at++;bool marked=c!=' ' && at<flags.Count && flags[at];if(open && !marked){output.Append(']');open=false;}if(marked && !open){output.Append('[');open=true;}output.Append(c);if(c!=' ')at++;}
            if(open)output.Append(']');return output.ToString();
        });return Regex.Replace(result,@"[ \t]+"," ").Trim();
    }
}
public static class QsoPhraseRepair {
    static readonly string[] phrases={"TNX FER QSO","TNX FOR QSO","TKS FER QSO","TNX FER CALL","TNX FOR CALL","TNX QSO","TNX CALL","PSE AGN","PSE RPT","PSE QRS","PSE QSY","PSE K","HW CPY","HW COPY","UR RST","MY NAME","MY QTH","MY RIG","MY ANT","MY PWR","BEST DX","BEST 73","HPE CU AGN","CU AGN","VY FB","VY GD","VY TNX","GD DX"};
    static bool OneEdit(string a,string b){
        if(Math.Abs(a.Length-b.Length)>1)return false;
        int i=0,j=0,edits=0;while(i<a.Length && j<b.Length){if(a[i]==b[j]){i++;j++;continue;}if(++edits>1)return false;if(a.Length>=b.Length)i++;if(b.Length>=a.Length)j++;}
        return edits+(a.Length-i)+(b.Length-j)==1;
    }
    public static string Format(string text){
        var tokens=Regex.Matches(text,@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+|[^A-Z0-9/\[<]+");
        var replacements=new Dictionary<int,string>();
        for(int at=0;at<tokens.Count;at++){
            string choice=null;int choiceAt=-1;bool ambiguous=false;
            foreach(string phrase in phrases){var words=phrase.Split(' ');int changed=-1,anchors=0;bool valid=true;
                for(int n=0;n<words.Length;n++){
                    int index=at+n*2;if(index>=tokens.Count || (n>0 && !Regex.IsMatch(tokens[index-1].Value,@"^[ \t]+$"))){valid=false;break;}
                    string actual=tokens[index].Value;
                    if(actual==words[n]){anchors+=actual.Length;continue;}
                    if(changed>=0 || actual.Length<2 || !Regex.IsMatch(actual,@"^[A-Z]+$") || QsoPhrases.Known(actual) || CwTokens.IsCallsign(actual) || !OneEdit(actual,words[n])){valid=false;break;}
                    changed=n;
                }
                if(!valid || changed<0 || anchors<3)continue;
                int target=at+changed*2;string value=words[changed];
                if(choice!=null && (choice!=value || choiceAt!=target)){ambiguous=true;break;}choice=value;choiceAt=target;
            }
            if(!ambiguous && choice!=null)replacements[choiceAt]="["+choice+"]";
        }
        var output=new System.Text.StringBuilder();for(int i=0;i<tokens.Count;i++){string replacement;output.Append(replacements.TryGetValue(i,out replacement)?replacement:tokens[i].Value);}return output.ToString();
    }
}
// A clear callsign provides evidence for damaged occurrences in the neighbouring
// exchange only. Reconstructed calls stay bracketed; other clear calls are immutable.
public static class AdjacentCallRepair {
 sealed class Word {public Match Match;public string Plain;public bool Uncertain,Anchor;public int Sequence;}
 static readonly Regex words=new Regex(@"<(?:AR|AS|BT|SK|KN)>|(?:[A-Z0-9/?]|\[[A-Z0-9/? ]*\])+|[=\r\n]",RegexOptions.Compiled);
 static string Plain(string value){return value.Replace("[","").Replace("]","").Replace(" ","");}
 static bool Near(string candidate,string call){
  if(candidate.Length<4||call.Length<5||Math.Abs(candidate.Length-call.Length)>1)return false;
  // Prefix and call-area digit must have some received support; do not invent a call from noise.
  int matches=0;foreach(char c in candidate)if(Char.IsDigit(c)&&call.IndexOf(c)>=0){matches++;break;}if(matches==0)return false;
  if(candidate==call)return true;
  if(candidate.Length==call.Length){int errors=0;for(int i=0;i<call.Length;i++)if(candidate[i]!=call[i])errors++;return errors<=1;}
  string shorter=candidate.Length<call.Length?candidate:call,longer=candidate.Length<call.Length?call:candidate;int x=0,y=0,skipped=0;while(x<shorter.Length&&y<longer.Length){if(shorter[x]==longer[y]){x++;y++;}else{y++;if(++skipped>1)return false;}}return true;
 }
 public static string Format(string text){
  var list=new List<Word>();int sequence=0;
  foreach(Match m in words.Matches(text)){string value=m.Value;
   if(value=="="||value=="\r"||value=="\n"||value=="K"||value=="KN"||value=="BK"||value=="<BT>"||value=="<SK>"||value=="<KN>"){sequence++;continue;}
   if(value.StartsWith("<",StringComparison.Ordinal))continue;
   bool uncertain=value.Contains("[")||value.Contains("?");
   string plain=Plain(value);list.Add(new Word{Match=m,Plain=plain,Uncertain=uncertain,Anchor=!uncertain&&CwTokens.IsCallsign(plain),Sequence=sequence});
  }
  var edits=new List<Tuple<int,int,string>>();
  for(int i=0;i<list.Count;i++){var word=list[i];if(word.Anchor||QsoPhrases.Known(word.Plain)||word.Plain.Contains("/")||word.Plain.Length>16)continue;
   // Leave the live, unfinished last word alone until a separator arrives.
   if(word.Match.Index+word.Match.Length==text.Length)continue;
   var candidates=new HashSet<string>();
   for(int j=Math.Max(0,i-18);j<list.Count&&j<=i+18;j++){var anchor=list[j];if(!anchor.Anchor||anchor.Plain.Contains("/")||Math.Abs(anchor.Sequence-word.Sequence)>1||Math.Abs(anchor.Match.Index-word.Match.Index)>180)continue;
    if(Near(word.Plain,anchor.Plain))candidates.Add(anchor.Plain);}
   if(candidates.Count!=1)continue;string call=candidates.First();
   // An unmarked invalid token needs a matching two-letter prefix.
   if(!word.Uncertain&&(word.Plain.Length<5||word.Plain.Substring(0,2)!=call.Substring(0,2)))continue;
   edits.Add(Tuple.Create(word.Match.Index,word.Match.Length,"["+call+"]"));
  }
  for(int i=edits.Count-1;i>=0;i--){var edit=edits[i];text=text.Remove(edit.Item1,edit.Item2).Insert(edit.Item1,edit.Item3);}return text;
 }
}
// Counts occurrences in the received stream, never refresh calls. Confirmed
// calls survive rolling history, but CLEAR starts a new listening session.
public sealed class QsoCallMemory {
    readonly HashSet<string> confirmed=new HashSet<string>();
    static readonly Regex tokens=new Regex(@"\[[^\]]*(?:\]|$)|<[^>]*(?:>|$)|[A-Z0-9/]+",RegexOptions.Compiled);
    public void Clear(){confirmed.Clear();}
    public string Format(string text,string raw){
        var counts=new Dictionary<string,int>();
        foreach(Match m in tokens.Matches(raw)){string value=m.Value;if(value[0]=='[' || value[0]=='<' || !CwTokens.IsCallsign(value))continue;int count;counts.TryGetValue(value,out count);counts[value]=count+1;if(count+1>=3 && confirmed.Count<128)confirmed.Add(value);}
        var calls=new List<string>(confirmed);calls.Sort((a,b)=>b.Length!=a.Length?b.Length.CompareTo(a.Length):String.CompareOrdinal(a,b));
        return tokens.Replace(text,m=>{
            string word=m.Value;if(word[0]=='[' || word[0]=='<' || confirmed.Contains(word))return word;
            // Portable prefixes/suffixes are part of a call, not QSO separators.
            if(word.Contains("/"))return word;
            var parts=new List<string>();int at=0,plain=0;
            while(at<word.Length){string found=null;foreach(string call in calls)if(at+call.Length<=word.Length && String.CompareOrdinal(word,at,call,0,call.Length)==0){found=call;break;}
                if(found==null){at++;continue;}if(at>plain)parts.Add(Separate(word.Substring(plain,at-plain)));parts.Add(found);at+=found.Length;plain=at;
            }
            if(plain<word.Length)parts.Add(Separate(word.Substring(plain)));return String.Join(" ",parts);
        });
    }
    static string Separate(string word){return Regex.Replace(word,@"73|TEST",m=>" "+m.Value+" ").Trim().Replace("  "," ");}
}
public static class QsoPhrases {
    // Only full dictionary segmentations, never edit characters or guess names.
    static readonly HashSet<string> words=new HashSet<string>((
        "CQ DE DX TEST TU TNX TKS THANKS FER FOR INFO INTO QSO AGN PSE PLS RST NAME OP OM YL XYL ES AND UR YOUR MY IS ARE HW CPY COPY BK KN SK AR AS CL QRZ " +
        "RR RRR OK FB VY SRI SORRY HPE CU CUL GL GD GM GA GE GN GB BEST 73 44 88 CAL CALL 599 559 579 589 5NN " +
        "WX TEMP RIG ANT PWR WATTS DIPOLE YAGI VERT VERTICAL CLOUDY BEAM QRP QRO HR NR DR NW WID WUD ABT RPT RPRT CFM CONDX SOLID NICE FINE ALSO ONLY WELL BT B4 " +
        "QRA QRB QRG QRH QRI QRK QRL QRM QRN QRQ QRS QRT QRU QRV QRW QRX QRY QSA QSB QSD QSK QSL QSM QSN QSP QSR QSS QSU QSV QSW QSX QSY QSZ QTA QTC QTH QTR").Split(' '));
    internal static bool Known(string word){return words.Contains(word) || (word.Length==3 && word[0]>='1' && word[0]<='5' && ((word[1]>='1' && word[1]<='9') || word[1]=='N') && ((word[2]>='1' && word[2]<='9') || word[2]=='N'));}
    public static string Format(string text){return QsoSpacing.Format(text);}
    public static string Split(string word){return QsoSpacing.Split(word);}
    internal static string DictionarySplit(string word){
        if(word.Length<4 || word.Length>64 || word[0]=='[' || word[0]=='<' || word.Contains("/") || Known(word) || CwTokens.IsCallsign(word))return word;
        // E E is the conventional trailing two-dot sign-off; never split E inside
        // arbitrary words. Keep the unsplit raw decoder text for future revisions.
        if(word.EndsWith("EE",StringComparison.Ordinal)){
            string prefix=word.Substring(0,word.Length-2),split=Segment(prefix);
            if(prefix=="TU" || prefix=="73" || prefix=="SK" || (split!=null && (prefix.EndsWith("TU") || prefix.EndsWith("73") || prefix.EndsWith("SK"))))return (split??prefix)+" E E";
        }
        return Segment(word)??word;
    }
    static string Segment(string word){
        int n=word.Length;var best=new string[n+1];var score=new int[n+1];var count=new int[n+1];var ambiguous=new bool[n+1];best[n]="";
        for(int i=n-1;i>=0;i--){score[i]=int.MinValue;for(int end=i+2;end<=n;end++){
            string part=word.Substring(i,end-i);if(!Known(part) || best[end]==null)continue;
            int candidate=part.Length*part.Length+score[end];
            if(best[i]==null || candidate>score[i]){best[i]=part+(end<n?" "+best[end]:"");score[i]=candidate;count[i]=count[end]+1;ambiguous[i]=ambiguous[end];}
            else if(candidate==score[i] && best[i]!=part+(end<n?" "+best[end]:""))ambiguous[i]=true;
        }}
        return best[0]!=null && count[0]>=2 && !ambiguous[0]?best[0]:null;
    }
}
}



