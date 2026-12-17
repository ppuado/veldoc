using System.Numerics.Tensors;

// Whisper uses a centred 25 ms Hann window every 10 ms, with Slaney-normalised filters.
static class LogMel
{
    const int Window=400, Bins=201, Frames=3000, Bands=80;
    static readonly float[][] Cosine=Basis(Math.Cos), Sine=Basis(Math.Sin);

    static float[][] Basis(Func<double,double> wave) =>
        Enumerable.Range(0,Bins).Select(k=>Enumerable.Range(0,Window).Select(i=>
            (float)(wave(Math.Tau*k*i/Window)*(.5-.5*Math.Cos(Math.Tau*i/Window)))).ToArray()).ToArray();

    static double Edge(int index)
    {
        var step=Math.Log(6.4)/27;
        var mel=index*(15+Math.Log(8)/step)/(Bands+1);
        return mel<15 ? mel*1000/15 : 1000*Math.Exp(step*(mel-15));
    }

    public static float[] Extract(ReadOnlySpan<short> audio)
    {
        var output=new float[Bands*Frames];
        Array.Fill(output,-10f);
        var edges=Enumerable.Range(0,Bands+2).Select(Edge).ToArray();
        Span<float> input=stackalloc float[Window], power=stackalloc float[Bins];
        for(int frame=0;frame<Frames && frame*160<audio.Length+Window/2;frame++)
        {
            for(int i=0;i<Window;i++)
            {
                var sample=Math.Abs(frame*160+i-Window/2);
                if(sample>=480000) sample=959998-sample;
                input[i]=sample<audio.Length ? audio[sample]/32768f : 0;
            }
            for(int k=0;k<Bins;k++)
            {
                var re=TensorPrimitives.Dot(input,Cosine[k]);
                var im=TensorPrimitives.Dot(input,Sine[k]);
                power[k]=re*re+im*im;
            }
            for(int b=0;b<Bands;b++)
            {
                double lo=edges[b],mid=edges[b+1],hi=edges[b+2],sum=0;
                for(int k=(int)(lo/40)+1;k<Bins && k*40<hi;k++)
                    sum+=power[k]*Math.Min((40*k-lo)/(mid-lo),(hi-40*k)/(hi-mid));
                output[b*Frames+frame]=(float)Math.Log10(Math.Max(1e-10,2*sum/(hi-lo)));
            }
        }
        var floor=output.Max()-8;
        for(int i=0;i<output.Length;i++) output[i]=(Math.Max(output[i],floor)+4)/4;
        return output;
    }
}
