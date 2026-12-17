using System;
using System.Runtime.InteropServices;

namespace FT710Local {
public sealed class RemoteOpusEncoder : IDisposable {
    const string Library = "libopus.so.0";
    readonly short[] pcm = new short[960];
    readonly byte[] payload = new byte[1275];
    IntPtr encoder;

    [DllImport(Library, CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr opus_encoder_create(int sampleRate,int channels,int application,out int error);
    [DllImport(Library, CallingConvention=CallingConvention.Cdecl)]
    static extern int opus_encoder_ctl(IntPtr encoder,int request,int value);
    [DllImport(Library, CallingConvention=CallingConvention.Cdecl)]
    static extern int opus_encode(IntPtr encoder,short[] pcm,int samples,byte[] result,int capacity);
    [DllImport(Library, CallingConvention=CallingConvention.Cdecl)]
    static extern void opus_encoder_destroy(IntPtr encoder);

    public RemoteOpusEncoder() {
        int error;
        encoder=opus_encoder_create(48000,1,2049,out error);
        if(encoder==IntPtr.Zero)throw new InvalidOperationException("Opus initialization failed: "+error);
        try {
            Set(4002,32000); // bitrate
            Set(4006,1);     // VBR
            Set(4010,5);     // complexity
            Set(4012,1);     // in-band FEC
            Set(4014,10);    // expected packet loss percentage
            Set(4016,0);     // DTX disabled
        } catch {Dispose();throw;}
    }

    void Set(int request,int value) {
        int status=opus_encoder_ctl(encoder,request,value);
        if(status!=0)throw new InvalidOperationException("Opus setting "+request+" failed: "+status);
    }

    public byte[] Encode(byte[] frame) {
        Buffer.BlockCopy(frame,32,pcm,0,pcm.Length*2);
        int count=opus_encode(encoder,pcm,pcm.Length,payload,payload.Length);
        if(count<1)throw new InvalidOperationException("Opus encode failed: "+count);
        var packet=new byte[32+count];
        Buffer.BlockCopy(frame,0,packet,0,32);
        packet[3]=2;
        Buffer.BlockCopy(payload,0,packet,32,count);
        return packet;
    }

    public void Dispose() {
        if(encoder==IntPtr.Zero)return;
        opus_encoder_destroy(encoder);
        encoder=IntPtr.Zero;
    }
}
}
