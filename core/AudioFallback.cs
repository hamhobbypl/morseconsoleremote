using System;

namespace FT710Local {
public static class AudioFallbackMode {
    public static bool IsActive(string radioId){return !RadioProtocol.IsSupportedId(radioId);}
}

public sealed class AudioBandPassFilter {
    readonly double b0,b1,b2,a1,a2;
    double x1,x2,y1,y2;

    public AudioBandPassFilter(int sampleRate,double centerHz,double bandwidthHz){
        if(sampleRate<=0||centerHz<=0||bandwidthHz<=0||centerHz>=sampleRate/2.0||
            centerHz-bandwidthHz/2.0<=0||centerHz+bandwidthHz/2.0>=sampleRate/2.0)
            throw new ArgumentOutOfRangeException("Bandpass frequencies must fit inside the audio sample rate.");
        double omega=2*Math.PI*centerHz/sampleRate;
        double alpha=Math.Sin(omega)*bandwidthHz/(2*centerHz);
        double a0=1+alpha;
        b0=alpha/a0;b1=0;b2=-alpha/a0;
        a1=-2*Math.Cos(omega)/a0;a2=(1-alpha)/a0;
    }

    public void Process(short[] input,short[] output,int count){
        if(input==null||output==null||count<0||count>input.Length||count>output.Length)
            throw new ArgumentOutOfRangeException("count");
        for(int i=0;i<count;i++){
            double x=input[i];
            double y=b0*x+b1*x1+b2*x2-a1*y1-a2*y2;
            x2=x1;x1=x;y2=y1;y1=y;
            if(y>short.MaxValue)y=short.MaxValue;
            else if(y<short.MinValue)y=short.MinValue;
            output[i]=(short)Math.Round(y);
        }
    }
}

public sealed class AudioSpectrumFrame {
    public readonly byte[] Levels;
    public readonly DateTime ReceivedUtc=DateTime.UtcNow;
    internal AudioSpectrumFrame(byte[] levels){Levels=levels;}
}

public sealed class AudioSpectrumAxis {
    public readonly long StartHz,SpanHz=3000;
    public readonly long? FrequencyHz;
    public readonly string Kind;

    public AudioSpectrumAxis(RadioState state){
        long? center=null;
        if(state!=null){
            if(state.Vfo=="0"&&state.A>0)center=state.A;
            else if(state.Vfo=="1"&&state.B>0)center=state.B;
        }
        if(center.HasValue){
            StartHz=center.Value-SpanHz/2;
            FrequencyHz=center;
            Kind="rf-synthetic";
        }else{
            StartHz=0;
            FrequencyHz=null;
            Kind="audio";
        }
    }
}

public sealed class AudioSpectrumGenerator {
    public const int FftSampleCount=8192;
    const int SampleRate=48000,FftSize=FftSampleCount,Hop=4096,LevelCount=850,MaxFrequencyHz=3000;
    readonly short[] samples=new short[FftSize];
    readonly double[] real=new double[FftSize],imaginary=new double[FftSize],window=new double[FftSize];
    readonly double windowSum;
    int writePosition,filled,samplesSinceFrame;
    volatile AudioSpectrumFrame latest;

    public AudioSpectrumGenerator(){
        for(int i=0;i<FftSize;i++){
            window[i]=0.5-0.5*Math.Cos(2*Math.PI*i/(FftSize-1));
            windowSum+=window[i];
        }
    }

    public AudioSpectrumFrame ReadLatest(){return latest;}

    public void Process(short[] input,int count){
        if(input==null||count<0||count>input.Length)throw new ArgumentOutOfRangeException("count");
        for(int i=0;i<count;i++){
            samples[writePosition]=input[i];
            writePosition=(writePosition+1)%FftSize;
            if(filled<FftSize)filled++;
            samplesSinceFrame++;
            if(filled==FftSize&&samplesSinceFrame>=Hop){
                latest=BuildFrame();
                samplesSinceFrame=0;
            }
        }
    }

    AudioSpectrumFrame BuildFrame(){
        int position=writePosition;
        for(int i=0;i<FftSize;i++){
            real[i]=samples[position]*window[i]/32768.0;
            imaginary[i]=0;
            if(++position==FftSize)position=0;
        }
        Transform(real,imaginary);
        var levels=new byte[LevelCount];
        double maxBin=MaxFrequencyHz*(double)FftSize/SampleRate;
        for(int i=0;i<levels.Length;i++){
            double bin=i*maxBin/(levels.Length-1);
            int lower=(int)bin,upper=Math.Min(FftSize/2,lower+1);
            double fraction=bin-lower;
            double first=2*Math.Sqrt(real[lower]*real[lower]+imaginary[lower]*imaginary[lower])/windowSum;
            double second=2*Math.Sqrt(real[upper]*real[upper]+imaginary[upper]*imaginary[upper])/windowSum;
            double magnitude=first+(second-first)*fraction;
            double db=20*Math.Log10(magnitude+1e-9);
            int level=(int)Math.Round((db+90)*255/90);
            levels[i]=(byte)(level<0?0:level>255?255:level);
        }
        return new AudioSpectrumFrame(levels);
    }

    static void Transform(double[] real,double[] imaginary){
        int n=real.Length;
        for(int i=1,j=0;i<n;i++){
            int bit=n>>1;
            for(; (j&bit)!=0;bit>>=1)j^=bit;
            j^=bit;
            if(i<j){
                double value=real[i];real[i]=real[j];real[j]=value;
                value=imaginary[i];imaginary[i]=imaginary[j];imaginary[j]=value;
            }
        }
        for(int size=2;size<=n;size<<=1){
            double angle=-2*Math.PI/size,stepReal=Math.Cos(angle),stepImaginary=Math.Sin(angle);
            for(int start=0;start<n;start+=size){
                double factorReal=1,factorImaginary=0;
                for(int offset=0;offset<size/2;offset++){
                    int even=start+offset,odd=even+size/2;
                    double oddReal=real[odd]*factorReal-imaginary[odd]*factorImaginary;
                    double oddImaginary=real[odd]*factorImaginary+imaginary[odd]*factorReal;
                    real[odd]=real[even]-oddReal;imaginary[odd]=imaginary[even]-oddImaginary;
                    real[even]+=oddReal;imaginary[even]+=oddImaginary;
                    double nextReal=factorReal*stepReal-factorImaginary*stepImaginary;
                    factorImaginary=factorReal*stepImaginary+factorImaginary*stepReal;
                    factorReal=nextReal;
                }
            }
        }
    }
}
}
