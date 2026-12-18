using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FT710Local {
public sealed class CwStatus {
    public string Text,Symbols;
    public double Wpm,LevelDb,ThresholdDb,SnrDb,Seconds,PitchHz;
    public bool Active,Tone;
}

// Streaming audio decoder: 48 kHz PCM -> 8 kHz -> overlapping Hann/Goertzel
// measurements -> hysteretic tone gate -> Morse timing. No CAT writes or audio output.
public sealed class CwDecoder {
    readonly object gate=new object();
    const int N=160,Hop=40;
    readonly double[] ring=new double[N],window=new double[N];
    readonly List<double> marks=new List<double>(),history=new List<double>(),gaps=new List<double>(),gapHistory=new List<double>();
    readonly StringBuilder text=new StringBuilder();
    int position,filled,hop,decimation;
    double sum,windowSum,coefficient,lower,upper,elapsed,dot=0.06,configuredWpm=20;
    double level=-120,threshold=-45,snr,peak=-90,transitionAt,candidateAt;
    bool decodeText=true;
    volatile bool enabled;bool key,candidate,wordWritten=true,discardMark,autoSpeed=true,autoThreshold=true;
    double manualThreshold=-40;
    readonly double[] levelHistory=new double[400],toneBank=new double[46],toneCoefficients=new double[46];
    int levelPosition,levelCount,measureCount;
    double noiseCut=-100,pitchHz=600,markPeak=-120;
    bool autoPitch,timingIdle;
    public static readonly Dictionary<string,string> Alphabet=new Dictionary<string,string> {
        {".-","A"},{"-...","B"},{"-.-.","C"},{"-..","D"},{".","E"},{"..-.","F"},
        {"--.","G"},{"....","H"},{"..","I"},{".---","J"},{"-.-","K"},{".-..","L"},
        {"--","M"},{"-.","N"},{"---","O"},{".--.","P"},{"--.-","Q"},{".-.","R"},
        {"...","S"},{"-","T"},{"..-","U"},{"...-","V"},{".--","W"},{"-..-","X"},
        {"-.--","Y"},{"--..","Z"},{"-----","0"},{".----","1"},{"..---","2"},{"...--","3"},
        {"....-","4"},{".....","5"},{"-....","6"},{"--...","7"},{"---..","8"},{"----.","9"},
        {".-.-.-","."},{"--..--",","},{"..--..","?"},{"-..-.","/"},{"-...-","<BT>"},{".-.-.","<AR>"},
        {"-....-","-"},{"-.--.","<KN>"},{"-.--.-",")"},{"---...",":"},{".----.","'"},
        {".-..-.","\""},{".--.-.","@"},{"...---...","<SOS>"},{"...-.-","<SK>"},{".-...","<AS>"},{"-.-.-","<KA>"},
        {"...-.","<SN>"},{"........","<ERR>"}
    };
    public CwDecoder(){for(int i=0;i<N;i++){window[i]=0.5-0.5*Math.Cos(2*Math.PI*i/(N-1));windowSum+=window[i];}for(int i=0;i<toneCoefficients.Length;i++)toneCoefficients[i]=2*Math.Cos(2*Math.PI*(300+i*20)/8000);Configure(600,20,true,-40,true);}
    void SetPitch(double value){pitchHz=value;coefficient=2*Math.Cos(2*Math.PI*value/8000);lower=2*Math.Cos(2*Math.PI*(value-180)/8000);upper=2*Math.Cos(2*Math.PI*(value+180)/8000);}
    public void Configure(int pitch,double wpm,bool automaticSpeed,double floorDb,bool automaticThreshold,bool automaticPitch=false){
        if(pitch<300 || pitch>1200 || wpm<5 || wpm>50 || floorDb < -80 || floorDb > -5)throw new ArgumentOutOfRangeException("CW configuration");
        lock(gate){
            SetPitch(pitch);autoPitch=automaticPitch;
            configuredWpm=wpm;autoSpeed=automaticSpeed;manualThreshold=floorDb;autoThreshold=automaticThreshold;ResetStream();
        }
    }
    public void SetActive(bool value){if(enabled==value)return;lock(gate){if(enabled==value)return;enabled=value;ResetStream();}}
    public void SetTextDecoding(bool value){lock(gate){if(decodeText==value)return;decodeText=value;ResetStream();}}
    public void ResetSignal(){lock(gate)ResetStream();}
    public void Clear(){lock(gate){text.Clear();recordingStart=0;ResetStream();}lock(displayGate){displayEpoch++;displayPending=null;displayRaw=displayText=displayFormattedRaw="";}lock(formatGate){callMemory.Clear();rawSnapshot=formattedSnapshot="";}}
    int recordingStart;
    public void BeginRecordingText(){lock(gate)recordingStart=text.Length;}
    public string RecordingText(){lock(gate)return text.ToString(Math.Min(recordingStart,text.Length),Math.Max(0,text.Length-recordingStart));}
    int simpleRunStart=-1,simpleRunCount;bool simpleRunMuted;
    void ResetStream(){
        simpleRunStart=-1;simpleRunCount=0;simpleRunMuted=false;
        Array.Clear(ring,0,N);position=filled=hop=decimation=0;sum=elapsed=transitionAt=candidateAt=0;
        key=candidate=discardMark=timingIdle=false;wordWritten=true;marks.Clear();gaps.Clear();gapHistory.Clear();history.Clear();dot=1.2/configuredWpm;
        level=-120;threshold=manualThreshold;snr=0;peak=-90;
        levelPosition=levelCount=measureCount=0;noiseCut=-100;Array.Clear(toneBank,0,toneBank.Length);
        // Separate receptions rather than silently joining their last/first words.
        if(text.Length>0 && text[text.Length-1]!=' ')text.Append(' ');
    }
    readonly QsoCallMemory callMemory=new QsoCallMemory();
    string rawSnapshot="",formattedSnapshot="";
    readonly object formatGate=new object();
    CwStatus FormatStatus(CwStatus status){lock(formatGate){if(status.Text!=rawSnapshot){rawSnapshot=status.Text;formattedSnapshot=CwReadability.Format(status.Text,callMemory);}status.Text=formattedSnapshot;}return status;}
    CwStatus RawStatus(){return new CwStatus{Text=text.ToString(),Symbols=Pattern(),Wpm=1.2/dot,LevelDb=level,ThresholdDb=threshold,SnrDb=snr,Seconds=elapsed,Active=enabled,Tone=key,PitchHz=pitchHz};}
    public CwStatus Snapshot(){CwStatus status;lock(gate)status=RawStatus();return FormatStatus(status);}
    readonly object displayGate=new object();
    string displayPending,displayRaw="",displayText="",displayFormattedRaw="";bool displayBusy;int displayEpoch;
    LiveFormatter displayFormatter=new LiveFormatter();int displayMemoryEpoch=-1;
    // Owned by the display worker. Keep recent context for corrections without
    // running the entire repair pipeline on the full recording for every letter.
    internal sealed class LiveFormatter {
        readonly QsoCallMemory memory=new QsoCallMemory();
        string prefix="",formatted="";
        string FormatPart(string raw){
            string result=CwReadability.Format(raw,memory);
            // The next raw letter can arrive before its formatted version.
            if(raw.EndsWith(" ",StringComparison.Ordinal) && !result.EndsWith(" ",StringComparison.Ordinal))result+=" ";
            return result;
        }
        public string Format(string raw){
            if(!raw.StartsWith(prefix,StringComparison.Ordinal))prefix=formatted="";
            int start=prefix.Length;
            if(raw.Length-start>1024){
                int cut=raw.LastIndexOf(' ',raw.Length-512)+1;
                if(cut>start){
                    formatted+=FormatPart(raw.Substring(start,cut-start));
                    prefix=raw.Substring(0,cut);
                    start=cut;
                }
            }
            return formatted+FormatPart(raw.Substring(start));
        }
    }
    // The UI only publishes the newest raw text and reads a completed result.
    // One worker coalesces updates, so a slow repair never queues old UI frames.
    public CwStatus TrySnapshot(){
        CwStatus status;if(!System.Threading.Monitor.TryEnter(gate))return null;
        try{status=RawStatus();}finally{System.Threading.Monitor.Exit(gate);}
        lock(displayGate){
            if(status.Text!=displayRaw){displayRaw=status.Text;displayPending=status.Text;
                if(!displayBusy){displayBusy=true;System.Threading.ThreadPool.QueueUserWorkItem(_=>FormatDisplay());}
            }
            // Publish the unformatted tail while the formatting worker catches up.
            status.Text=status.Text.StartsWith(displayFormattedRaw,StringComparison.Ordinal)
                ? displayText+status.Text.Substring(displayFormattedRaw.Length)
                : status.Text;
        }
        return status;
    }
    void FormatDisplay(){
        while(true){string raw;int epoch;
            lock(displayGate){if(displayPending==null){displayBusy=false;return;}raw=displayPending;displayPending=null;epoch=displayEpoch;}
            if(epoch!=displayMemoryEpoch){displayFormatter=new LiveFormatter();displayMemoryEpoch=epoch;}
            string result;
            try{result=displayFormatter.Format(raw);}catch(Exception){result=raw;}
            lock(displayGate){if(epoch==displayEpoch){displayText=result;displayFormattedRaw=raw;}}
        }
    }
    public void Process(short[] pcm,int frames,int channels){
        lock(gate){
            if(!enabled || frames==0)return;
            int channel=0;
            if(channels>1){long left=0,right=0;for(int i=0;i<frames;i++){left+=Math.Abs((int)pcm[i*channels]);right+=Math.Abs((int)pcm[i*channels+1]);}if(right>left)channel=1;}
            for(int i=0;i<frames;i++){
                sum+=pcm[i*channels+channel]/32768.0;
                if(++decimation<6)continue;
                ring[position]=sum/6;position=(position+1)%N;sum=0;decimation=0;
                if(filled<N)filled++;if(++hop<Hop)continue;hop=0;elapsed+=0.005;
                if(filled==N)Measure();
            }
        }
    }
    double Power(double c){
        double a=0,b=0;
        for(int i=0;i<N;i++){double next=ring[(position+i)%N]*window[i]+c*a-b;b=a;a=next;}
        return Math.Max(1e-16,(a*a+b*b-c*a*b)*2/(windowSum*windowSum));
    }
    void Measure(){
        measureCount++;
        if(autoPitch && measureCount%4==0){
            int best=0;for(int i=0;i<toneBank.Length;i++){toneBank[i]=toneBank[i]*0.75+Power(toneCoefficients[i])*0.25;if(toneBank[i]>toneBank[best])best=i;}
            int current=Math.Max(0,Math.Min(45,(int)Math.Round((pitchHz-300)/20)));
            double bestLevel=10*Math.Log10(Math.Max(1e-16,toneBank[best]));
            if(measureCount>=24 && toneBank[best]>1e-7 && toneBank[best]>toneBank[current]*1.6 && bestLevel>Math.Max(noiseCut+3,peak-6)){
                double target=300+best*20;
                if(Math.Abs(target-pitchHz)>=40){
                    // Change only for a credible signal, not moving peaks in filtered noise.
                    // Preserve the measured noise floor through retuning to avoid repeated squelch warmup.
                    SetPitch(target);marks.Clear();gaps.Clear();gapHistory.Clear();history.Clear();key=candidate=false;transitionAt=candidateAt=elapsed;
                    wordWritten=true;peak=Math.Max(peak,bestLevel);
                    if(decodeText && text.Length>0 && text[text.Length-1]!=' ')Append(" ");
                }
            }
        }
        double power=Power(coefficient),noise=(Power(lower)+Power(upper))*0.5;
        level=10*Math.Log10(power);double noiseDb=10*Math.Log10(Math.Max(1e-16,noise));snr=level-noiseDb;
        peak=Math.Max(level,peak-0.005);
        levelHistory[levelPosition]=level;levelPosition=(levelPosition+1)%levelHistory.Length;levelCount=Math.Min(levelHistory.Length,levelCount+1);
        if(levelCount>=80 && measureCount%20==0){double[] sorted=new double[levelCount];Array.Copy(levelHistory,sorted,levelCount);Array.Sort(sorted);noiseCut=sorted[(int)(levelCount*0.15)]+18;}
        // In a narrow CW filter the adjacent bins contain little noise. Measure the
        // noise distribution in the actual CW channel as well, including idle periods.
        threshold=autoThreshold?Math.Max(-65,Math.Max(noiseCut,Math.Max(noiseDb+8,peak-14))):manualThreshold;
        double energy=0;
        for(int i=0;i<N;i++){double sample=ring[(position+i)%N];energy+=sample*sample*window[i];}
        double coherence=power/Math.Max(1e-16,energy/windowSum);
        bool on=level>threshold-(key?4:0) && snr>(key?3:6) && coherence>(key?0.10:0.18);
        if(!decodeText){
            if(on!=candidate){candidate=on;candidateAt=elapsed;}
            if(candidate!=key && elapsed-candidateAt>=0.009){key=candidate;transitionAt=candidateAt;}
            return;
        }
        if(key)markPeak=Math.Max(markPeak,level);
        if(on!=candidate){candidate=on;candidateAt=elapsed;}
        if(candidate!=key && elapsed-candidateAt>=0.009){
            // The sample clock, rather than the UI/audio callback interval, measures elements.
            double t=candidateAt;
            if(key){
                double duration=t-transitionAt;
                if(!discardMark && level<markPeak-5 && (autoSpeed?duration>=0.014 && duration<1.2:duration>=Math.Max(0.014,dot*0.35) && duration<dot*6)){
                    timingIdle=false;
                    // A slower first dash must be measured, not discarded by the old speed.
                    if(autoSpeed && history.Count==0 && duration>dot*2)dot=Math.Max(0.024,Math.Min(0.240,duration/3));
                    history.Add(duration);if(history.Count>40)history.RemoveAt(0);AdaptSpeed();if(marks.Count<25)marks.Add(duration);wordWritten=false;
                }
                discardMark=false;
            }else {double silence=t-transitionAt;FlushGap(silence);if(marks.Count>0){gaps.Add(silence);if(silence<dot*1.55){gapHistory.Add(silence);if(gapHistory.Count>40)gapHistory.RemoveAt(0);}}}
            key=candidate;transitionAt=t;if(key)markPeak=level;
        }
        if(!key)FlushGap(elapsed-transitionAt);
        else if(elapsed-transitionAt>Math.Max(1.5,dot*7)){marks.Clear();gaps.Clear();discardMark=true;}
    }
    void AdaptSpeed(){
        if(!autoSpeed || history.Count<2)return;
        double bestScore=0,bestDot=dot;
        // Robust 1:3 model fitting: long tuning/carrier pulses and noise outliers
        // cannot pull an entire k-means cluster away from the actual dots/dashes.
        for(double candidateDot=0.024;candidateDot<=0.240;candidateDot+=0.001){
            double score=0;int dots=0,dashes=0;
            foreach(double duration in history){
                double ratio=duration/candidateDot;
                double dotError=(ratio-1)/0.22,dashError=(ratio-3)/0.5;
                score+=Math.Max(Math.Exp(-0.5*dotError*dotError),Math.Exp(-0.5*dashError*dashError));
                if(Math.Abs(ratio-1)<0.4)dots++;if(Math.Abs(ratio-3)<0.7)dashes++;
            }
            if(dots==0 || dashes==0 || dots+dashes<history.Count*0.6)continue;
            if(score>bestScore){bestScore=score;bestDot=candidateDot;}
        }
        if(bestScore>=history.Count*0.6)dot=bestDot;
    }
    string Pattern(){var s=new StringBuilder();foreach(double length in marks)s.Append(length<2*dot?'.':'-');return s.ToString();}
    double LetterGap(){
        // Keep a margin above observed element gaps, including hand-key jitter.
        if(gapHistory.Count<5)return dot*1.80;
        double[] sorted=gapHistory.OrderBy(g=>g).ToArray();
        return Math.Max(dot*1.65,Math.Min(dot*2.15,sorted[(int)(sorted.Length*0.8)]*1.55));
    }
    void FlushGap(double gap){
        if(gap>=LetterGap() && marks.Count>0){
            Append(MorseTiming.Decode(marks,gaps,dot));marks.Clear();gaps.Clear();
        }
        // A new transmission can use a completely different speed. Retaining the
        // previous station's pulse history can otherwise reject every new dash.
        if(autoSpeed && !timingIdle && gap>=Math.Max(0.8,dot*8)){
            history.Clear();gapHistory.Clear();timingIdle=true;
        }
        if(gap>=dot*4.8 && !wordWritten){if(text.Length>0 && text[text.Length-1]!=' ')Append(" ");wordWritten=true;}
    }
    void Append(string value){
        if(value=="E" || value=="T"){
            if(simpleRunStart<0)simpleRunStart=text.Length;
            simpleRunCount++;
            if(simpleRunCount>=8){
                if(!simpleRunMuted){text.Length=simpleRunStart;recordingStart=Math.Min(recordingStart,text.Length);simpleRunMuted=true;}
                return;
            }
        }else if(value.Trim().Length==0){if(simpleRunMuted)return;}
        else{simpleRunStart=-1;simpleRunCount=0;simpleRunMuted=false;}
        text.Append(value);
        if(text.Length>12000){int removed=text.Length-10000;text.Remove(0,removed);recordingStart=Math.Max(0,recordingStart-removed);if(simpleRunStart>=0)simpleRunStart=Math.Max(0,simpleRunStart-removed);}
    }
}
}















