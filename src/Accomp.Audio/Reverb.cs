namespace Kampala.Accomp.Audio;

/// <summary>
/// 잔향(Freeverb: Jezar, 공개 도메인 알고리즘). 맥 AVAudioUnitReverb mediumHall 자리.
/// 안드로이드 FluidSynth 잔향 설정(roomsize 0.7, damp 0.4, width 1)과 같은 값을 쓴다
/// </summary>
sealed class Reverb
{
    sealed class Comb(int size)
    {
        readonly float[] buf = new float[size];
        int i;
        float store;
        public float Feedback, Damp1, Damp2;
        public float Process(float x)
        {
            var y = buf[i];
            store = y * Damp2 + store * Damp1;
            buf[i] = x + store * Feedback;
            if (++i >= buf.Length) i = 0;
            return y;
        }
    }

    sealed class Allpass(int size)
    {
        readonly float[] buf = new float[size];
        int i;
        public float Process(float x)
        {
            var b = buf[i];
            var y = -x + b;
            buf[i] = x + b * 0.5f;
            if (++i >= buf.Length) i = 0;
            return y;
        }
    }

    static readonly int[] CombTuning = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
    static readonly int[] AllpassTuning = [556, 441, 341, 225];
    const int Spread = 23;
    const float FixedGain = 0.015f, ScaleRoom = 0.28f, OffsetRoom = 0.7f, ScaleDamp = 0.4f;

    readonly Comb[] combL, combR;
    readonly Allpass[] allL, allR;
    float wet1, wet2;

    public Reverb(double sampleRate, float roomSize = 0.7f, float damp = 0.4f, float width = 1.0f)
    {
        var k = sampleRate / 44100.0;
        combL = CombTuning.Select(t => new Comb((int)(t * k))).ToArray();
        combR = CombTuning.Select(t => new Comb((int)((t + Spread) * k))).ToArray();
        allL = AllpassTuning.Select(t => new Allpass((int)(t * k))).ToArray();
        allR = AllpassTuning.Select(t => new Allpass((int)((t + Spread) * k))).ToArray();
        var fb = roomSize * ScaleRoom + OffsetRoom;
        var d = damp * ScaleDamp;
        foreach (var c in combL.Concat(combR)) { c.Feedback = fb; c.Damp1 = d; c.Damp2 = 1 - d; }
        wet1 = width / 2 + 0.5f;
        wet2 = (1 - width) / 2;
    }

    /// <summary>입력(L, R)을 받아 잔향만 내보냄(원음 없음)</summary>
    public (float l, float r) Process(float inL, float inR)
    {
        var input = (inL + inR) * FixedGain;
        float outL = 0, outR = 0;
        for (var i = 0; i < combL.Length; i++) { outL += combL[i].Process(input); outR += combR[i].Process(input); }
        for (var i = 0; i < allL.Length; i++) { outL = allL[i].Process(outL); outR = allR[i].Process(outR); }
        return (outL * wet1 + outR * wet2, outR * wet1 + outL * wet2);
    }
}
