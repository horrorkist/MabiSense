using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace GameOverlayCapture.Services;

// Small RBF SVM. Only a preview build includes the weights, which are read
// on first use. No image buffers, training data or inference runtime are loaded.
internal static class PetakModel
{
    internal const int Count=37;
    private static readonly Lazy<(double Weight,byte[] Features)[]> vectors=new(()=>
    {
        using var stream=typeof(PetakModel).Assembly.GetManifestResourceStream("MabiSense.Petak.svm");
        if(stream==null) return [];
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.Split('\t'))
            .Select(row=>(double.Parse(row[0],CultureInfo.InvariantCulture),Convert.FromBase64String(row[1])))
            .ToArray();
    });

    internal static double Kernel(ReadOnlySpan<byte> a,ReadOnlySpan<byte> b)
    {
        int squared=0;
        for(int j=0;j<Count;j++)
        {
            int d=a[j]-b[j];
            squared+=d*d;
        }
        return Math.Exp(-.55*squared/(80*80))+.2;
    }

    internal static double Score(ReadOnlySpan<byte> features)
    {
        double score=0;
        foreach(var (weight,vector) in vectors.Value) score+=weight*Kernel(features,vector);
        return score;
    }
}

internal sealed class PetakWindow
{
    private long? start,first;
    private bool done;

    internal void Confirm(decimal hp,long at)
    {
        if(hp<84m) done=true;
        if(PetakScan.InRange(hp)) start??=at;
    }

    internal void Interrupt()=>first=null;

    internal bool Searching(long now)=>!done && start is long tick && now>=tick && now-tick<16000;

    internal bool Observe(double? score,long sampled,long now,bool visible)
    {
        if(!visible || !Searching(now) || sampled<start || sampled>now || now-sampled>450)
        {
            first=null;
            return false;
        }
        if(score is null) return false; // Allow one occluded sample.
        if(score<.25) { first=null; return false; }
        if(first is not long prior || sampled-prior>450)
        {
            first=sampled;
            return false;
        }
        if(sampled-prior<100) return false;
        done=true;
        return true;
    }
}
