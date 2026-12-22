using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace FT710Local {
public static class CwTests {
    sealed class Generator {
        readonly List<short> pcm=new List<short>();readonly Random random=new Random(710);
        public double Pitch=600,Amplitude=0.15,Noise=0,Jitter=0,NarrowNoise=0,LetterSpace=3,ElementSpace=1;
        double noiseI,noiseQ;
        long sample;
        public void Segment(double seconds,bool tone){
            int count=(int)Math.Round(seconds*48000*(1+(random.NextDouble()*2-1)*Jitter));
            for(int i=0;i<count;i++){
                double ramp=Math.Min(1,Math.Min(i/96.0,(count-1-i)/96.0));
                double value=(tone?Amplitude*ramp*Math.Sin(2*Math.PI*Pitch*sample/48000):0)+(random.NextDouble()*2-1)*Noise;
                if(NarrowNoise>0){noiseI=0.99*noiseI+0.14106736*(random.NextDouble()*2-1);noiseQ=0.99*noiseQ+0.14106736*(random.NextDouble()*2-1);value+=NarrowNoise*(noiseI*Math.Cos(2*Math.PI*Pitch*sample/48000)+noiseQ*Math.Sin(2*Math.PI*Pitch*sample/48000));}
                pcm.Add((short)Math.Round(Math.Max(-0.99,Math.Min(0.99,value))*32767));sample++;
            }
        }
        public short[] Encode(string text,double wpm){
            double unit=1.2/wpm;Segment(0.3,false);
            string[] words=text.Split(' ');
            for(int w=0;w<words.Length;w++){
                for(int c=0;c<words[w].Length;c++){
                    string code=CwDecoder.Alphabet.First(x=>x.Value==words[w][c].ToString()).Key;
                    for(int j=0;j<code.Length;j++){Segment(unit*(code[j]=='.'?1:3),true);if(j+1<code.Length)Segment(unit*ElementSpace,false);}
                    if(c+1<words[w].Length)Segment(unit*LetterSpace,false);
                }
                if(w+1<words.Length)Segment(unit*7,false);
            }
            Segment(unit*10+0.3,false);return pcm.ToArray();
        }
        public short[] Raw(double seconds,bool tone){Segment(seconds,tone);Segment(1,false);return pcm.ToArray();}
    }
    static void Feed(CwDecoder decoder,short[] samples,bool stereo){
        // Deliberately split in non-20-ms, non-decimation-aligned chunks.
        int[] sizes={137,960,701,240,13};int pos=0,n=0;
        while(pos<samples.Length){int frames=Math.Min(sizes[n++%sizes.Length],samples.Length-pos);short[] block=new short[frames*(stereo?2:1)];
            for(int i=0;i<frames;i++)block[stereo?i*2+1:i]=samples[pos+i];decoder.Process(block,frames,stereo?2:1);pos+=frames;}
    }
    static void Equal(string name,string actual,string expected,TextWriter w){
        if(actual.Trim()!=expected)throw new Exception("CW FAIL "+name+": expected ["+expected+"], got ["+actual+"]");w.WriteLine("PASS CW: "+name+" = "+actual.Trim());
    }
    sealed class IdentificationCat : ICatIo {
        readonly string reply;public string LastCommand;
        public IdentificationCat(string reply){this.reply=reply;}
        public string Query(string command,string prefix){LastCommand=command;return reply;}
        public void Write(string command){}
    }
    sealed class VfoCat : ICatIo {
        public readonly List<string> Commands=new List<string>();
        public string Query(string command,string prefix){
            Commands.Add(command);
            if(command=="FA;")return "FA007100000;";
            if(command=="FB;")return "FB014000000;";
            if(command=="VS;")return "VS1;";
            throw new Exception("Unexpected CAT query "+command);
        }
        public void Write(string command){}
    }
    static void TestRadioIdentification(TextWriter w){
        foreach(string id in new[]{"ID0800;","ID0761;"}){
            var cat=new IdentificationCat(id);string radioId=new RadioProtocol(cat,RadioProfile.All[0],0).Identify();
            if(cat.LastCommand!="ID;"||radioId!=id.Substring(2,4))throw new Exception("CAT FAIL identification command or returned ID");
        }
        if(new RadioProtocol(new IdentificationCat("ID0840;"),RadioProfile.All[0],0).Identify()!="0840"||
            RadioProtocol.IsSupportedId("0840")||!RadioProtocol.IsVfoReadableId("0840")||!AudioFallbackMode.IsActive("0840"))
            throw new Exception("CAT FAIL ID 0840 must allow VFO reads but remain in audio fallback");
        var vfoCat=new VfoCat();var vfo=new RadioProtocol(vfoCat,RadioProfile.All[0],0).SnapshotVfo();
        if(vfo.A!=7100000||vfo.B!=14000000||vfo.Vfo!="1"||vfo.Tx!=-1||
            String.Join(",",vfoCat.Commands.ToArray())!="FA;,FB;,VS;")
            throw new Exception("CAT FAIL read-only VFO snapshot for ID 0840");
        bool rejected=false;
        try{new RadioProtocol(new IdentificationCat("ID0000;"),RadioProfile.All[0],0).Identify();}
        catch(IOException){rejected=true;}
        if(!rejected||RadioProfile.All[0].RadioId!="0800")throw new Exception("CAT FAIL unsupported radio ID or FT-710 profile ID");
        w.WriteLine("PASS CAT: full support for 0800/0761; ID 0840 reads VFO only; rejects other IDs");
    }
    static double FilterRms(double frequency){
        const int sampleRate=48000;var input=new short[sampleRate];var output=new short[sampleRate];
        for(int i=0;i<input.Length;i++)input[i]=(short)Math.Round(12000*Math.Sin(2*Math.PI*frequency*i/sampleRate));
        new AudioBandPassFilter(sampleRate,700,300).Process(input,output,input.Length);
        double sum=0;for(int i=sampleRate/4;i<sampleRate;i++)sum+=(double)output[i]*output[i];
        return Math.Sqrt(sum/(sampleRate*3/4));
    }
    static void TestAudioFallbackFilter(TextWriter w){
        if(!AudioFallbackMode.IsActive(null)||!AudioFallbackMode.IsActive("")||!AudioFallbackMode.IsActive("0000")||
            AudioFallbackMode.IsActive("0800")||AudioFallbackMode.IsActive("0761"))
            throw new Exception("AUDIO FAIL fallback radio identity selection");
        double center=FilterRms(700),lower=FilterRms(550),upper=FilterRms(850),low=FilterRms(300),high=FilterRms(1500);
        if(center<8000||lower<center*0.60||upper<center*0.60||low>center*0.25||high>center*0.25)
            throw new Exception("AUDIO FAIL 300 Hz bandpass centered at 700 Hz: "+center+" "+lower+" "+upper+" "+low+" "+high);
        w.WriteLine("PASS AUDIO: unknown CAT enables fallback and 550–850 Hz bandpass passes 700 Hz while attenuating out-of-band tones");
    }
    static void TestAudioSpectrum(TextWriter w){
        const int sampleRate=48000;var pcm=new short[AudioSpectrumGenerator.FftSampleCount];
        for(int i=0;i<pcm.Length;i++)pcm[i]=(short)Math.Round(9000*Math.Sin(2*Math.PI*700*i/sampleRate));
        var generator=new AudioSpectrumGenerator();generator.Process(pcm,pcm.Length);
        var frame=generator.ReadLatest();
        if(frame==null||frame.Levels.Length!=850)
            throw new Exception("AUDIO FAIL full-band audio spectrum frame");
        int peak=Array.IndexOf(frame.Levels,frame.Levels.Max());
        double peakHz=peak*3000.0/(frame.Levels.Length-1);
        if(Math.Abs(peakHz-700)>12||frame.Levels[peak]<150)
            throw new Exception("AUDIO FAIL spectrum peak for a 700 Hz input tone: "+peakHz+" Hz level "+frame.Levels[peak]);
        w.WriteLine("PASS AUDIO: full-band audio produces an 850-bin synthetic 0–3000 Hz spectrum with a 700 Hz tone peak");
    }
    static void TestAudioSpectrumAxis(TextWriter w){
        var state=new RadioState{A=7100000,B=14000000,Vfo="1",Mode="3"};
        var axis=new AudioSpectrumAxis(state);
        if(axis.Kind!="rf-synthetic"||axis.StartHz!=13998500||axis.SpanHz!=3000||
            !axis.FrequencyHz.HasValue||axis.FrequencyHz.Value!=14000000)
            throw new Exception("AUDIO FAIL active VFO-centered synthetic RF axis");
        state.Mode="7";
        var reverseCwAxis=new AudioSpectrumAxis(state);
        if(reverseCwAxis.StartHz!=axis.StartHz||reverseCwAxis.FrequencyHz!=axis.FrequencyHz)
            throw new Exception("AUDIO FAIL synthetic RF axis must not depend on mode");
        var missing=new AudioSpectrumAxis(null);
        if(missing.Kind!="audio"||missing.StartHz!=0||missing.SpanHz!=3000||missing.FrequencyHz.HasValue)
            throw new Exception("AUDIO FAIL missing CAT frequency should retain an audio axis without a false marker");
        state.Vfo="2";
        if(new AudioSpectrumAxis(state).FrequencyHz.HasValue)
            throw new Exception("AUDIO FAIL unknown active VFO should not invent a frequency marker");
        w.WriteLine("PASS AUDIO: synthetic 3 kHz axis centers and marks active VFO, independent of mode; missing VFO falls back to audio axis");
    }
    static void TestRfTransportSelection(TextWriter w){
        if(Ft710Rf.ResolveTransport("auto",null)!=null||
            Ft710Rf.ResolveTransport("auto","")!=null||
            Ft710Rf.ResolveTransport("auto","0000")!=null||
        Ft710Rf.ResolveTransport("auto","0840")!=null||
            Ft710Rf.ResolveTransport("auto","0761")!="usbCdc"||
            Ft710Rf.ResolveTransport("auto","0800")!="ft4222"||
            Ft710Rf.ResolveTransport("ft4222","0761")!="ft4222"||
            Ft710Rf.ResolveTransport("usbCdc","0800")!="usbCdc"||
            Ft710Rf.ResolveTransport("rawUsb","0761")!="rawUsb")
            throw new Exception("RF FAIL radio-ID transport selection or explicit override");
        using(var waiting=new Ft710Rf("auto","/unused",0)){
            waiting.Enable(true);
            for(int i=0;i<100&&waiting.Status!="Waiting for CAT radio ID...";i++)Thread.Sleep(10);
            waiting.SetRadioId(null);waiting.SetRadioId("0000");
            if(waiting.ActiveTransport!=null||waiting.Status!="Waiting for CAT radio ID...")
                throw new Exception("RF FAIL auto started a transport before CAT identified a supported radio");
        }
        foreach(string[] selection in new[]{new[]{"0761","usbCdc"},new[]{"0800","ft4222"}}){
            using(var radio=new Ft710Rf("auto","/unused",0)){
                radio.SetRadioId(selection[0]);
                if(radio.ActiveTransport!=selection[1])
                    throw new Exception("RF FAIL auto selection for radio ID "+selection[0]);
            }
        }
        w.WriteLine("PASS RF: auto waits for a supported CAT ID, selects USB CDC for 0761 and FT4222 for 0800; explicit transports override");
    }
    static byte[] BuildRfPacket(bool zeroTrailer,bool fourByteFrequency=false,int spanCode=4){
        var packet=new byte[4096];packet[2917]=4;packet[2932]=(byte)spanCode;
        if(fourByteFrequency)Array.Copy(new byte[]{0x07,0x10,0x00,0x00},0,packet,2964,4);
        else Array.Copy(new byte[]{0x00,0x07,0x10,0x00,0x00},0,packet,2964,5);
        if(!zeroTrailer)for(int i=4080;i<4096;i+=4){packet[i]=255;packet[i+1]=1;packet[i+2]=238;packet[i+3]=1;}
        return packet;
    }
    static void TestRawRfStream(TextWriter w){
        var source=new byte[4113];Array.Copy(BuildRfPacket(true,true,1),0,source,17,4096);
        var assembler=new RfFrameAssembler(true,true,true);var frame=null as RfFrame;
        foreach(int[] range in new[]{new[]{0,401},new[]{401,1200},new[]{1601,2512}}){
            var chunk=new byte[range[1]];Array.Copy(source,range[0],chunk,0,chunk.Length);
            frame=assembler.Feed(chunk,chunk.Length,4,7100000,4);
            if(range[0]!=1601&&frame!=null)throw new Exception("RF FAIL partial raw USB frame was published");
        }
        if(frame==null||assembler.ZeroTrailerCandidates<2||assembler.InvalidFrames==0||assembler.FramesParsed!=1||frame.Levels.Length!=850||frame.Frequency!=7100000||
            frame.NominalSpanHz!=20000||frame.SpanHz!=21494||frame.StartHz!=7089253)
            throw new Exception("RF FAIL raw USB trailer resynchronization: candidates="+assembler.ZeroTrailerCandidates+" invalid="+assembler.InvalidFrames+" parsed="+assembler.FramesParsed+" last="+assembler.LastRejected+
                " frame="+(frame==null?"null":frame.Frequency+" "+frame.NominalSpanHz+" "+frame.SpanHz+" "+frame.StartHz));
        w.WriteLine("PASS RF: raw USB CDC resynchronizes zero-trailer SPI frames across split reads");
    }
    static void TestFramedRfStream(TextWriter w){
        var packet=BuildRfPacket(false,true,1);
        var assembler=new RfFrameAssembler(false,true);var frame=assembler.Feed(packet,packet.Length,4,7100000,4);
        if(frame==null||assembler.FramesParsed!=1||frame.Levels.Length!=850||frame.Frequency!=7100000||
            frame.NominalSpanHz!=20000||frame.SpanHz!=21494||frame.StartHz!=7089253)
            throw new Exception("RF FAIL framed USB CDC packet parsing");
        w.WriteLine("PASS RF: framed USB CDC packet markers and metadata");
    }
    static void TestLegacyRfPacket(TextWriter w){
        var packet=BuildRfPacket(false);var assembler=new RfFrameAssembler();var frame=assembler.Feed(packet,packet.Length);
        if(frame==null||frame.Frequency!=7100000||frame.NominalSpanHz!=20000||frame.SpanHz!=21494)
            throw new Exception("RF FAIL legacy FT4222 frame parsing");
        w.WriteLine("PASS RF: legacy FT4222 five-byte frequency encoding");
    }
    public static void Run(TextWriter w){
        TestRadioIdentification(w);
        TestAudioFallbackFilter(w);
        TestAudioSpectrum(w);
        TestAudioSpectrumAxis(w);
        TestRfTransportSelection(w);
        TestRawRfStream(w);
        TestFramedRfStream(w);
        TestLegacyRfPacket(w);
        var live=new CwDecoder.LiveFormatter();
        Equal("Live boundary before pending letter",live.Format("CQDE ")+"S","CQ DE S",w);
        string history=String.Concat(Enumerable.Repeat("CQ DE SP1ABC 599 TEST ",100));
        if(live.Format(history)!=history || live.Format(history+"CQDE ")!=history+"CQ DE ")
            throw new Exception("CW FAIL live history boundary");
        Equal("Live history replaced",live.Format("RST599 ")+"K","RST 599 K",w);
        const string phrase="CQ CQ DE SP1ABC 599 TEST /?";
        foreach(int speed in new[]{8,12,20,30,40}){
            var decoder=new CwDecoder();decoder.Configure(600,speed,false,-40,true);decoder.SetActive(true);
            Feed(decoder,new Generator().Encode(phrase,speed),false);Equal("PCM decode "+speed+" WPM",decoder.Snapshot().Text,phrase,w);
        }
        foreach(int pitch in new[]{450,700,950}){
            var decoder=new CwDecoder();decoder.Configure(pitch,20,true,-40,true);decoder.SetActive(true);
            Feed(decoder,new Generator{Pitch=pitch+12,Noise=0.03,Jitter=0.08}.Encode(phrase,22),true);
            Equal("Stereo, noise, jitter, +12Hz at "+pitch+" Hz",decoder.Snapshot().Text,phrase,w);
        }
        foreach(int speed in new[]{12,30}){
            var decoder=new CwDecoder();decoder.Configure(600,20,true,-40,true);decoder.SetActive(true);
            Feed(decoder,new Generator().Encode(phrase,speed),false);Equal("Auto WPM starts at 20, receives "+speed,decoder.Snapshot().Text,phrase,w);
        }
        var weak=new CwDecoder();weak.SetActive(true);
        Feed(weak,new Generator{Amplitude=0.006,Noise=0.003}.Encode("CQ TEST",20),false);Equal("Weak tone with noise",weak.Snapshot().Text,"CQ TEST",w);
        var manual=new CwDecoder();manual.Configure(600,18,false,-30,false);manual.SetActive(true);
        Feed(manual,new Generator().Encode("PARIS 12345",18),false);Equal("Manual threshold",manual.Snapshot().Text,"PARIS 12345",w);
        foreach(string kind in new[]{"silence","noise","off-frequency","continuous"}){
            var decoder=new CwDecoder();decoder.SetActive(true);var gen=new Generator();
            if(kind=="noise")gen.Noise=0.03;if(kind=="off-frequency")gen.Pitch=1100;
            Feed(decoder,gen.Raw(4,kind=="continuous"||kind=="off-frequency"),false);Equal("Reject "+kind,decoder.Snapshot().Text,"",w);
        }
        var paused=new CwDecoder();Feed(paused,new Generator().Encode("CQ",20),false);Equal("Inactive decoder",paused.Snapshot().Text,"",w);
        paused.SetActive(true);Feed(paused,new Generator().Encode("CQ",20),false);paused.SetActive(false);
        Feed(paused,new Generator().Encode("TEST",20),false);Equal("Paused preserves text without decoding",paused.Snapshot().Text,"CQ",w);
        paused.Clear();Equal("Clear resets output",paused.Snapshot().Text,"",w);
        var actualStyle=new Generator{Pitch=710,Amplitude=0.3,NarrowNoise=0.03};
        actualStyle.Encode("CQ TEST",36);actualStyle.Segment(12,false);
        var autoTone=new CwDecoder();autoTone.Configure(600,20,true,-40,true,true);autoTone.SetActive(true);
        Feed(autoTone,actualStyle.Encode("TEST RC6U RC6U",36),false);
        Equal("Auto tone + narrowband noise + 12 s pause + 36 WPM",autoTone.Snapshot().Text,"CQ TEST TEST RC6U RC6U",w);
        if(Math.Abs(autoTone.Snapshot().PitchHz-710)>30)throw new Exception("CW FAIL auto tone lock");
        w.WriteLine("PASS CW: auto tone tracked "+autoTone.Snapshot().PitchHz+" Hz from 600 Hz starting point");
        foreach(int speed in new[]{12,20,30,40}){
            var decoder=new CwDecoder();decoder.Configure(600,speed,false,-40,true);decoder.SetActive(true);
            Feed(decoder,new Generator{LetterSpace=1.95,Jitter=0.08}.Encode("CQ DE SP1ABC QTH TEST",speed),false);
            Equal("Short letter spaces with jitter at "+speed,decoder.Snapshot().Text,"CQ DE SP1ABC QTH TEST",w);
        }
        var uneven=new CwDecoder();uneven.Configure(600,20,true,-40,true);uneven.SetActive(true);
        Feed(uneven,new Generator{Jitter=0.22,Noise=0.01}.Encode(phrase,20),false);Equal("Hand-key timing 22 percent jitter",uneven.Snapshot().Text,phrase,w);
        var joined=new CwDecoder();joined.Configure(600,20,false,-40,true);joined.SetActive(true);
        Feed(joined,new Generator{LetterSpace=1.48}.Encode("CQ",20),false);Equal("Joined CQ recovered with uncertainty",joined.Snapshot().Text,"[CQ]",w);
        double unit=0.06;string combined="-.-.--.-";
        double[] durations=combined.Select(c=>unit*(c=='.'?1:3)).ToArray();double[] spaces=Enumerable.Repeat(unit,7).ToArray();spaces[3]=unit*1.45;
        Equal("Measured internal gap identifies CQ",MorseTiming.Decode(durations,spaces,unit),"[CQ]",w);
                string estimated=MorseTiming.Decode(durations,Enumerable.Repeat(unit,7).ToArray(),unit);
        if(!estimated.StartsWith("[") || !estimated.EndsWith("]") || estimated.Length<3 || estimated.Contains("□") || estimated.Contains("?"))throw new Exception("Ambiguous reading must be a bracketed estimate");
        w.WriteLine("PASS CW: ambiguous timing produces estimate "+estimated);
        var timingRandom=new Random(710);
        for(int run=0;run<200;run++){
            int count=1+run%25;var uncertainMarks=new double[count];var uncertainGaps=new double[Math.Max(0,count-1)];
            for(int i=0;i<count;i++)uncertainMarks[i]=unit*(0.1+timingRandom.NextDouble()*6);
            for(int i=0;i<uncertainGaps.Length;i++)uncertainGaps[i]=unit*(0.4+timingRandom.NextDouble()*1.6);
            string decoded=MorseTiming.Decode(uncertainMarks,run%2==0?uncertainGaps:new double[0],unit);
            if(String.IsNullOrEmpty(decoded) || decoded=="[]" || decoded.Contains("□"))throw new Exception("Missing estimate for noisy or long symbol sequence");
        }
        w.WriteLine("PASS CW: 200 irregular/long/missing-gap inputs always yield a reading");
        foreach(string name in new[]{"<AR>","<BT>","<SK>","<KN>","<AS>","<SOS>"}){
            string code=CwDecoder.Alphabet.First(x=>x.Value==name).Key;
            var gen=new Generator();gen.Segment(.3,false);foreach(char element in code){gen.Segment(unit*(element=='.'?1:3),true);gen.Segment(unit,false);}gen.Segment(.6,false);
            var decoder=new CwDecoder();decoder.SetActive(true);Feed(decoder,gen.Raw(.2,false),false);Equal("Preserve joined prosign "+name,decoder.Snapshot().Text,name,w);
        }
        foreach(string call in new[]{"SP1ABC","RC6U","K1A","3D2RR","4U1UN","SP100TEST","EA8/SP1ABC/P","SP1ABC/MM"}){
            if(CwTokens.Scan(call).Count!=1 || CwTokens.Scan(call)[0].Kind!=CwTokenKind.Callsign)throw new Exception("Callsign color missing: "+call);
        }
        if(CwTokens.Scan("599").Single().Kind!=CwTokenKind.Report)throw new Exception("Missing report color");
        foreach(string ordinary in new[]{"CQ","DE","TEST","73","QXX","ABC123","123ABC"})if(CwTokens.Scan(ordinary).Count!=0)throw new Exception("False token color: "+ordinary);
        var colored=CwTokens.Scan("CQ DE SP1ABC/P QTH QRL? <AR><SK> [SP1ABC]");
        if(colored.Count!=6 || colored.Count(t=>t.Kind==CwTokenKind.Prosign)!=2 || colored.Count(t=>t.Kind==CwTokenKind.QCode)!=2 || colored.Last().Kind!=CwTokenKind.Uncertain)throw new Exception("Mixed token colors or uncertain-span precedence failed");
        w.WriteLine("PASS CW: callsigns, portable suffixes, Q codes, prosigns, uncertain spans and negative tokens");
#if !HEADLESS
        using(var view=new CwTextView()){
            view.CreateControl();view.UpdateText("SP1ABC QTH <SK> [SP1ABC]");
            foreach(var token in CwTokens.Scan(view.Text)){view.Select(token.Start,token.Length);if(view.SelectionColor.ToArgb()!=CwTokens.ColorFor(token.Kind).ToArgb())throw new Exception("Rich text color mismatch");}
            view.Select(0,6);view.UpdateText("SP1ABC QTH <SK> [SP1ABC] CQ");if(view.SelectionStart!=0 || view.SelectionLength!=6 || view.SelectedText!="SP1ABC")throw new Exception("Incoming text disrupted selection");
            Equal("Plain text retained for copying",view.Text,"SP1ABC QTH <SK> [SP1ABC] CQ",w);
        }
#endif
        foreach(var speeds in new[]{new[]{40,10},new[]{10,40},new[]{30,12}}){
            var switched=new CwDecoder();switched.Configure(600,20,true,-40,true);switched.SetActive(true);
            Feed(switched,new Generator().Encode("CQ CQ DE SP1ABC TEST",speeds[0]),false);
            Feed(switched,new Generator().Encode("CQ CQ DE W8FJ TEST",speeds[1]),false);
            string decoded=switched.Snapshot().Text.Trim();w.WriteLine("SPEED SWITCH "+speeds[0]+" -> "+speeds[1]+": "+decoded);
            if(!decoded.EndsWith("CQ DE W8FJ TEST"))throw new Exception("CW FAIL speed reacquisition "+speeds[0]+" -> "+speeds[1]);
        }
        w.WriteLine("CW TESTS SUCCESS (generated PCM only; no radio or audio device opened)");
    }
}
}





