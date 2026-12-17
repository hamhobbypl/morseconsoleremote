using System;
using System.Collections.Generic;
using System.Linq;
namespace FT710Local {
// Recovery uses measured gaps, never a callsign dictionary or a guessed sentence.
public static class MorseTiming {
    public static string Decode(IList<double> marks,IList<double> gaps,double dot){
        if(marks.Count==0)return "";
        if(marks.Count>24 || marks.Any(d=>d<dot*0.35 || d>dot*4.8))return Estimate(marks,gaps,dot);
        string pattern=new string(marks.Select(d=>d<dot*2?'.':'-').ToArray());
        string known;
        // Joined procedural signals are intentional; never split a known symbol.
        if(CwDecoder.Alphabet.TryGetValue(pattern,out known))return known;
        if(gaps.Count!=marks.Count-1 || pattern.Length>14)return Estimate(marks,gaps,dot);
        var candidates=new List<Tuple<double,string>>();
        Search(pattern,gaps,dot,0,"",0,0,candidates);
        var ranked=candidates.OrderByDescending(c=>c.Item1).ToArray();
        if(ranked.Length==0 || (ranked.Length>1 && ranked[0].Item1-ranked[1].Item1<0.2))return Estimate(marks,gaps,dot);
        return "["+ranked[0].Item2+"]";
    }
    // Minimum negative log-likelihood path over symbol sequences. Scores are
    // relative timing likelihoods, not calibrated confidence percentages.
    static double Cost(double measured,double expected,double spread){
        double ratio=Math.Max(0.02,measured)/expected;
        double z=Math.Log(ratio)/spread;return Math.Min(60,0.5*z*z);
    }
    static string Estimate(IList<double> marks,IList<double> gaps,double dot){
        dot=Math.Max(0.001,dot);int n=marks.Count;
        var scores=Enumerable.Repeat(double.PositiveInfinity,n+1).ToArray();
        var paths=new string[n+1];scores[0]=0;paths[0]="";
        var alphabet=CwDecoder.Alphabet.OrderBy(e=>e.Key,StringComparer.Ordinal).ToArray();
        for(int at=0;at<n;at++){
            foreach(var symbol in alphabet){
                int end=at+symbol.Key.Length;if(end>n)continue;
                double score=scores[at]+1.8; // prior against unnecessary splits
                if(symbol.Value.StartsWith("<"))score+=0.7;
                else if(!Char.IsLetterOrDigit(symbol.Value[0]))score+=2.5; // punctuation is less common in a CW exchange
                for(int i=0;i<symbol.Key.Length;i++){
                    score+=Cost(marks[at+i]/dot,symbol.Key[i]=='.'?1:3,0.32);
                    if(i>0){double gap=at+i-1<gaps.Count?gaps[at+i-1]/dot:1;score+=Cost(gap,1,0.38);}
                }
                if(at>0){double gap=at-1<gaps.Count?gaps[at-1]/dot:1;score+=Cost(gap,3,0.65);}
                if(score<scores[end]){scores[end]=score;paths[end]=paths[at]+symbol.Value;}
            }
        }
        return "["+paths[n]+"]";
    }
    static void Search(string pattern,IList<double> gaps,double dot,int at,string text,int count,double score,List<Tuple<double,string>> result){
        if(at==pattern.Length){if(count>=2)result.Add(Tuple.Create(score,text));return;}
        if(count>=3)return;
        for(int length=1;length<=5 && at+length<=pattern.Length;length++){
            string letter;if(!CwDecoder.Alphabet.TryGetValue(pattern.Substring(at,length),out letter) || letter.Length!=1 || !Char.IsLetterOrDigit(letter[0]))continue;
            int end=at+length;double next=score;
            if(end<pattern.Length){
                double boundary=gaps[end-1]/dot;
                // A boundary must be longer than ordinary element spacing.
                if(boundary<1.28)continue;
                double[] inner=gaps.Where((g,i)=>i!=end-1).Select(g=>g/dot).OrderBy(g=>g).ToArray();
                double ordinary=inner.Length==0?1:inner[inner.Length/2];
                if(boundary<ordinary*1.30)continue;
                next+=boundary-1.50;
            }
            // Penalize leaving a conspicuously long gap inside a character.
            for(int i=at;i<end-1;i++)next-=Math.Max(0,gaps[i]/dot-1.20)*2;
            Search(pattern,gaps,dot,end,text+letter,count+1,next,result);
        }
    }
}
}



