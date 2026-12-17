using System.Runtime.InteropServices;

static class WaveInput
{
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct WaveFormat
    {
        public ushort Format,Channels;
        public uint Rate,BytesPerSecond;
        public ushort Alignment,Bits,Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct WaveHeader
    {
        public nint Data;
        public uint Length,Recorded;
        public nuint User;
        public uint Flags,Loops;
        public nint Next,Reserved;
    }

    [DllImport("winmm.dll")]
    static extern uint waveInOpen(out nint handle,uint device,ref WaveFormat format,nint callback,nint instance,uint flags);
    [DllImport("winmm.dll")]
    static extern uint waveInPrepareHeader(nint handle,nint header,uint size);
    [DllImport("winmm.dll")]
    static extern uint waveInAddBuffer(nint handle,nint header,uint size);
    [DllImport("winmm.dll")]
    static extern uint waveInStart(nint handle);
    [DllImport("winmm.dll")]
    static extern uint waveInStop(nint handle);
    [DllImport("winmm.dll")]
    static extern uint waveInReset(nint handle);
    [DllImport("winmm.dll")]
    static extern uint waveInUnprepareHeader(nint handle,nint header,uint size);
    [DllImport("winmm.dll")]
    static extern uint waveInClose(nint handle);

    static uint Open(out nint handle,uint flags)
    {
        var format=new WaveFormat {Format=1,Channels=1,Rate=16000,BytesPerSecond=32000,Alignment=2,Bits=16};
        return waveInOpen(out handle,uint.MaxValue,ref format,0,0,flags);
    }
    public static bool Supported()=>Open(out _,1)==0; // WAVE_FORMAT_QUERY, no capture
    static void Check(uint result)
    {
        if(result!=0) throw new IOException("Microphone unavailable.");
    }

    // One pinned buffer covers Whisper's 30 second window. The extension terminates
    // this short-lived process on cancellation, including during native inference.
    public static async Task<int> Record(short[] samples,Action started)
    {
        var headers=GC.AllocateArray<WaveHeader>(1,pinned:true);
        var header=Marshal.UnsafeAddrOfPinnedArrayElement(headers,0);
        var size=(uint)Marshal.SizeOf<WaveHeader>();
        var pin=GCHandle.Alloc(samples,GCHandleType.Pinned);
        try
        {
            headers[0].Data=pin.AddrOfPinnedObject();
            headers[0].Length=(uint)samples.Length*2;
            Check(Open(out var handle,0));
            try
            {
                Check(waveInPrepareHeader(handle,header,size));
                try
                {
                    Check(waveInAddBuffer(handle,header,size));
                    Check(waveInStart(handle));
                    started();
                    var command=Task.Run(Console.ReadLine);
                    if(await Task.WhenAny(command,Task.Delay(TimeSpan.FromSeconds(30)))==command &&
                       await command!="finish") throw new OperationCanceledException();
                    Check(waveInStop(handle)); // Return the current, possibly partial buffer.
                }
                finally
                {
                    var reset=waveInReset(handle);
                    Check(waveInUnprepareHeader(handle,header,size));
                    Check(reset);
                }
                return checked((int)headers[0].Recorded/2);
            }
            finally { waveInClose(handle); }
        }
        finally
        {
            pin.Free();
            GC.KeepAlive(headers);
        }
    }
}
