using System;using System.Collections.Generic;using System.Linq;using System.Text.RegularExpressions;
namespace FT710Local {
// Display assistance only. The decoder's audio and original recording remain untouched.
public sealed class RbnCallAssist {
 static readonly Regex token=new Regex(@"(?<![A-Z0-9/])(?:[A-Z0-9/]|\[[A-Z0-9/]+\])+(?![A-Z0-9/])",RegexOptions.Compiled);
 public string Details{get;private set;}
 public static bool OneError(string a,string b){if(Math.Abs(a.Length-b.Length)>1)return false;int i=0,j=0,errors=0;while(i<a.Length && j<b.Length){if(a[i]==b[j]){i++;j++;continue;}if(++errors>1)return false;if(a.Length>=b.Length)i++;if(b.Length>=a.Length)j++;}return errors+a.Length-i+b.Length-j==1;}
 public const int RadiusHz=200;
 public string Format(string text,CwSpot[] spots,long frequency,DateTime now,bool mark=false){
  Details="";if(String.IsNullOrEmpty(text) || frequency<=0)return text;
  var calls=spots.Where(s=>s!=null && s.IsFresh(now) && Math.Abs(s.Frequency-frequency)<=RadiusHz && CwTokens.IsCallsign(s.Call)).Select(s=>s.Call.ToUpperInvariant()).Distinct().ToArray();
  if(calls.Length==0)return text;
  int start=Math.Max(0,text.Length-1200);while(start>0 && start<text.Length && !Char.IsWhiteSpace(text[start-1]))start++;
  var replacements=new Dictionary<int,string>();var notes=new List<string>();
  var hits=new Dictionary<string,List<Match>>();
  foreach(Match m in token.Matches(text,start)){
   // Never correct an unfinished token: its final letter may still be arriving.
   bool unfinished=m.Index+m.Length==text.Length;
   string raw=m.Value.Replace("[","").Replace("]","");
   // Exact embedded RBN calls need spacing, not a guessed character correction.
   // Preserve valid complete calls and portable suffixes rather than chopping them.
   if(!raw.Contains("/") && !CwTokens.IsCallsign(raw)){
    var embedded=calls.Where(c=>!c.Contains("/") && raw.Contains(c)).ToArray();
    if(embedded.Length==1){string call=embedded[0];int at=raw.IndexOf(call,StringComparison.Ordinal);
     if(raw.IndexOf(call,at+call.Length,StringComparison.Ordinal)<0){
      string before=raw.Substring(0,at),after=raw.Substring(at+call.Length);
      if((!unfinished || after.Length>0) && !before.Any(Char.IsDigit) && !after.Any(Char.IsDigit) && !m.Value.Contains("[")){
       after=Regex.Replace(after,@"^FBDR(?=[A-Z]{2,16}$)","FB DR ");
       replacements[m.Index]=(before+" "+call+" "+after).Trim();notes.Add(raw+" → "+replacements[m.Index]);continue;
      }
     }
    }
   }
   if(unfinished)continue;
   if(raw.Length<4 || raw.Length>12 || raw.Contains("/") || !Regex.IsMatch(raw,@"[A-Z]") || !Regex.IsMatch(raw,@"[0-9]") || calls.Contains(raw))continue;
   var candidates=calls.Where(c=>!c.Contains("/") && OneError(raw,c)).ToArray();
   if(candidates.Length!=1)continue;
   // Independent token occurrences may contain different single-character errors.
   // Group evidence by the unique RBN candidate, never by UI refresh count.
   string key=candidates[0];List<Match> list;if(!hits.TryGetValue(key,out list)){list=new List<Match>();hits[key]=list;}list.Add(m);
  }
  foreach(var pair in hits){if(pair.Value.Count<2)continue;foreach(var m in pair.Value){replacements[m.Index]=pair.Key;string note=m.Value+" → "+pair.Key;if(!notes.Contains(note))notes.Add(note);}}
  if(replacements.Count==0)return text;
  Details="RBN-assisted callsign (not confirmed by audio): "+String.Join("; ",notes.ToArray());
  return token.Replace(text,m=>{
   string value;
   if(!replacements.TryGetValue(m.Index,out value))return m.Value;
   if(!mark)return value;
   return String.Join(" ",value.Split(' ').Select(part=>calls.Contains(part)?"\u0001"+part+"\u0002":part));
  });
 }
}
}
