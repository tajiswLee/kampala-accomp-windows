namespace Kampala.Accomp.Core;

/// <summary>
/// 연주 순서를 따라가며 다음 마디를 정한다. 리더의 이동·구간 반복·엔딩 요청을 마디 경계에서 반영한다. 맥 Conductor.swift와 같음.
/// 재생기는 마디가 시작되기 조금 전에 Next()를 부른다. 그 뒤에 들어온 요청은 다음 경계에 반영된다.
/// </summary>
public sealed class Conductor
{
    public abstract record Step
    {
        /// <summary>마디 번호(엔딩이면 null)</summary>
        public int? BarNumber => this switch { Bar b => b.Number, Partial p => p.Number, _ => null };
        public sealed record Bar(int Number) : Step;
        /// <summary>시작 지점: 마디를 그 박(0부터)부터만. 1박(0)이어도 이것(재생기가 앞 쉼표를 건너뜀)</summary>
        public sealed record Partial(int Number, int From) : Step;
        public sealed record Ending : Step;
    }

    /// <summary>Index = 연주 순서 안의 위치, AtPhraseEnd = 프레이즈 끝에서, FromBeat = 시작 지점이면 그 박(0부터)</summary>
    public sealed record Jump(int Index, bool AtPhraseEnd, int? FromBeat = null);

    public Song Song { get; }
    public IReadOnlyList<int> Order { get; }
    /// <summary>마지막으로 내준 마디의 연주 순서 위치. 시작 전 -1</summary>
    public int Index { get; private set; } = -1;
    public Jump? Pending { get; private set; }
    public bool Loop { get; set; }
    public bool EndingRequested { get; private set; }
    readonly List<int> intro = [];
    bool finished;

    public Conductor(Song song, bool intro = false)
    {
        Song = song;
        Order = song.PlayOrder;
        if (intro && song.IntroBars is { Length: 2 } r)
            this.intro.AddRange(Enumerable.Range(r[0], r[1] - r[0] + 1));
    }

    /// <summary>다음에 연주할 것. 곡이 끝났으면 null</summary>
    public Step? Next()
    {
        if (finished) return null;
        if (EndingRequested) { finished = true; return new Step.Ending(); }
        if (Pending is { } p && (intro.Count > 0 || Index < 0 || !p.AtPhraseEnd || IsPhraseEnd(Order[Index])))
        {
            intro.Clear();
            Pending = null;
            Index = p.Index;
            return p.FromBeat is int f ? new Step.Partial(Order[Index], f) : new Step.Bar(Order[Index]);
        }
        if (intro.Count > 0) { var b = intro[0]; intro.RemoveAt(0); return new Step.Bar(b); }
        if (Loop && Index >= 0 && IsSectionEnd(Order[Index]))
        {
            Index = SectionRunStart(Index);
            return new Step.Bar(Order[Index]);
        }
        Index++;
        if (Index >= Order.Count) { finished = true; return null; }
        return new Step.Bar(Order[Index]);
    }

    /// <summary>마디로 이동 예약. 같은 마디가 여러 번 있으면 지금보다 뒤의 가장 가까운 것, 없으면 마지막 것. 같은 예약이면 취소</summary>
    public void Request(int bar, bool atPhraseEnd, int? fromBeat = null)
    {
        var hits = Enumerable.Range(0, Order.Count).Where(i => Order[i] == bar).ToList();
        if (hits.Count == 0) return;
        var target = hits.Cast<int?>().FirstOrDefault(i => i > Index) ?? hits[^1];
        if (Pending?.Index == target && Pending?.FromBeat == fromBeat) { Pending = null; return; }
        Pending = new Jump(target, atPhraseEnd, fromBeat);
    }

    /// <summary>지금 마디가 끝나면 이동·엔딩이 일어나는지(드럼 필인용)</summary>
    public bool WillJumpAfterCurrent
    {
        get
        {
            if (EndingRequested) return true;
            if (Pending is not { } p || Index < 0) return false;
            return !p.AtPhraseEnd || IsPhraseEnd(Order[Index]);
        }
    }

    /// <summary>지금 마디가 끝나면 시작 지점으로 넘어가는지(재생기가 지금 마디 끝 쉼표를 잘라 냄)</summary>
    public bool WillJumpToCueAfterCurrent => !EndingRequested && Pending?.FromBeat is not null && WillJumpAfterCurrent;

    public void Cancel() => Pending = null;
    public void RequestEnding() { EndingRequested = true; Pending = null; }

    /// <summary>예약된 이동 뒤에 이어질 구간 이름. 끝이면 "끝"</summary>
    public string After(Jump jump)
    {
        var i = jump.Index;
        var section = Song.SectionName(Order[i]);
        while (i + 1 < Order.Count && Order[i + 1] == Order[i] + 1 && Song.SectionName(Order[i + 1]) == section) i++;
        return i + 1 < Order.Count ? Song.SectionName(Order[i + 1]) : "끝";
    }

    /// <summary>연주 순서에서 지금 마디 뒤에 처음 나오는 다른 구간의 마디(없으면 null). 페달 "다음 구간으로"</summary>
    public int? NextSectionBar
    {
        get
        {
            if (Index < 0) return Order.Count > 0 ? Order[0] : null;
            if (Index >= Order.Count) return null;
            var now = Song.SectionName(Order[Index]);
            return Order.Skip(Index + 1).Cast<int?>().FirstOrDefault(b => Song.SectionName(b!.Value) != now);
        }
    }

    public (int start, int end) SectionRange(int bar)
    {
        var starts = Song.Sections.Select(s => s.Start).ToList();
        var start = starts.LastOrDefault(s => s <= bar, 1);
        var end = starts.FirstOrDefault(s => s > bar, Song.Bars.Count + 1) - 1;
        return (start, end);
    }

    public bool IsSectionEnd(int bar) => SectionRange(bar).end == bar;

    /// <summary>프레이즈 = 구간 안에서 4마디씩. 구간의 마지막 마디도 프레이즈 끝</summary>
    public bool IsPhraseEnd(int bar)
    {
        var (s, e) = SectionRange(bar);
        return (bar - s + 1) % 4 == 0 || bar == e;
    }

    /// <summary>연주 순서에서 지금 구간이 시작된 위치(구간 반복용)</summary>
    int SectionRunStart(int i)
    {
        var j = i;
        var (s, e) = SectionRange(Order[i]);
        while (j > 0 && Order[j - 1] == Order[j] - 1 && Order[j - 1] >= s && Order[j - 1] <= e) j--;
        return j;
    }
}
