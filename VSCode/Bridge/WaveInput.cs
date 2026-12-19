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

    // Queue multiple buffers before starting the device. While Windows fills the
    // next one, copy the completed audio and immediately recycle its header.
    public static async Task Record(Action<ReadOnlyMemory<short>> append,Action started,CancellationToken token)
    {
        const int buffers=12, block=4000; // 250 ms per buffer at 16 kHz
        const uint done=1; // WHDR_DONE
        var headers=GC.AllocateArray<WaveHeader>(buffers,pinned:true);
        var samples=GC.AllocateArray<short>(buffers*block,pinned:true);
        var size=(uint)Marshal.SizeOf<WaveHeader>();
        nint Header(int i)=>Marshal.UnsafeAddrOfPinnedArrayElement(headers,i);
        int prepared=0,next=0;
        void Drain(bool recording,nint device)
        {
            for(int i=0;i<buffers && (Volatile.Read(ref headers[next].Flags)&done)!=0;i++)
            {
                int count=checked((int)headers[next].Recorded)/sizeof(short);
                if(count>block || (recording && count==0)) throw new IOException();
                if(count>0) append(samples.AsMemory(next*block,count));
                if(recording)
                {
                    headers[next].Recorded=0;
                    Check(waveInAddBuffer(device,Header(next),size));
                }
                next=(next+1)%buffers;
            }
        }

        Check(Open(out var handle,0));
        try
        {
            for(int i=0;i<buffers;i++)
            {
                headers[i].Data=Marshal.UnsafeAddrOfPinnedArrayElement(samples,i*block);
                headers[i].Length=block*sizeof(short);
                Check(waveInPrepareHeader(handle,Header(i),size));
                prepared++;
                Check(waveInAddBuffer(handle,Header(i),size));
            }
            Check(waveInStart(handle));
            started();
            var command=Task.Run(Console.ReadLine);
            long lastBuffer=Environment.TickCount64;
            while(!command.IsCompleted)
            {
                token.ThrowIfCancellationRequested();
                if((Volatile.Read(ref headers[next].Flags)&done)!=0)
                {
                    Drain(true,handle);
                    lastBuffer=Environment.TickCount64;
                }
                // A working device returns PCM even in silence.
                else if(Environment.TickCount64-lastBuffer>5000) throw new IOException();
                await Task.Delay(40,token);
            }
            if(await command!="finish") throw new OperationCanceledException();
            Check(waveInStop(handle));
            Check(waveInReset(handle));
            Drain(false,handle); // Includes the final partial buffer, in queue order.
        }
        finally
        {
            waveInReset(handle);
            for(int i=0;i<prepared;i++) waveInUnprepareHeader(handle,Header(i),size);
            waveInClose(handle);
            Array.Clear(samples);
            GC.KeepAlive(headers);
        }
    }
}
