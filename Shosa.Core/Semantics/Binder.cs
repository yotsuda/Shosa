using System.Globalization;
using Shosa.Core.Motion;
using Shosa.Core.Syntax;

namespace Shosa.Core.Semantics;

/// <summary>
/// Syntax tree to <see cref="ScoreIr"/>: resolves names, gives every word its meaning, expands
/// the poses and moves the file defines, settles which track has each part of the body at each
/// moment, lays the clips out in time, and reports what does not make sense (SH1xxx).
/// It reads the red tree and never throws on a broken one: an event it cannot understand
/// still takes its time, so one bad word does not shift everything after it.
/// </summary>
public static class Binder
{
    /// <param name="score">The score to bind ("" is the unnamed one); null binds every score the file has, a clip each.</param>
    /// <param name="songs">Reads the song a `music` line names; null where there is nothing to read one with.</param>
    /// <param name="styles">With `using "shosa:…"` lines: where in the tree the text of Shosa's own files of parts is, start and end.</param>
    public static (ScoreIr Score, List<Diagnostic> Diagnostics) Bind(SyntaxTree tree, string? score = null, SongSource? songs = null, IReadOnlyList<(int Start, int End)>? styles = null)
    {
        var names = tree.Root.ChildNodes(SyntaxKind.ScoreDecl).Select(s => s.Token(SyntaxKind.Identifier, 1)?.Text ?? "").Distinct().ToList();
        var result = new ScoreIr { Name = score ?? "" };
        result.Scores.AddRange(names);

        // A score is bound by itself: its tempo, its song and its dancers are its own.
        // A file with no score yet is still checked, as far as it goes.
        IEnumerable<string?> runs = score is not null ? [score] : names.Count > 0 ? names : new string?[] { null };
        var diagnostics = new List<Diagnostic>();
        var seen = new HashSet<(string, int, int)>();
        foreach (string? name in runs)
        {
            var (bound, found) = new BinderRun(tree, name, songs) { Styles = styles ?? [] }.Run();
            result.Clips.AddRange(bound.Clips);
            foreach (var (move, length) in bound.MoveLengths)
                result.MoveLengths.TryAdd(move, length);
            foreach (var pose in bound.Poses.Where(p => !result.Poses.Contains(p)))
                result.Poses.Add(pose);
            diagnostics.AddRange(found.Where(d => seen.Add((d.Code, d.Span.Start, d.Span.Length))));
        }
        return (result, diagnostics);
    }
}

/// <param name="scoreName">The score to bind; null in a file that has none.</param>
internal sealed class BinderRun(SyntaxTree tree, string? scoreName, SongSource? songs)
{
    private const double Epsilon = 1e-6;

    /// <summary>Where in the tree the text of Shosa's own files of parts is (`using "shosa:basics"`), start and end.</summary>
    public IReadOnlyList<(int Start, int End)> Styles { get; init; } = [];

    private sealed class DancerSpec
    {
        public string Id = "", Name = "", Figure = "";
        public string? Model;
        /// <summary>How tall the preview draws the character, in metres to the top of its hair (`height 1.5m`); null for its own height.</summary>
        public double? ModelHeight;
        /// <summary>The part of the song it sings (`sings melody`), and where that is written.</summary>
        public string? Sings;
        public TextSpan SingsSpan;
        /// <summary>The hand that holds a mic (`mic right`): right, left or both; null for none.</summary>
        public string? Mic;
        /// <summary>What the hands throw (`juggles balls`): balls, clubs or rings; null for nothing.</summary>
        public string? Juggles;
        public TextSpan JugglesSpan;
        public double X, Z, FacingDeg, Delay;
        public bool Mirror, Free;
        public HashSet<string>? In;
    }

    /// <summary>
    /// One word on one channel before the overlaps are settled. Its segment's T0..T1 is here the
    /// word's own time — from the beat it is written at, for its length — which is when it has
    /// the part; <see cref="Resolve"/> makes the way there of it. A word that a loop wraps over its
    /// end is two of these with one Order; Start is where the word itself begins.
    /// </summary>
    /// <param name="Stance">A pose's own word: where a part is kept, not something done.</param>
    /// <param name="Rows">The `&amp;` groups it is in, and its row in each.</param>
    private sealed record Raw(Seg Seg, int[] Priority, int Order, double Start, double Since, bool Stance = false, (int Group, int Row)[]? Rows = null);

    /// <summary>
    /// How long before its beat a part sets out (DESIGN.md 50.2). The feet in the second half of
    /// the word before and no longer than this many seconds, so a foot stands on the beat and is
    /// carried off it; a sharp word in no more than these; anything else in all of the word before.
    /// </summary>
    internal const double StepSeconds = 0.5, SharpSeconds = 0.15;

    /// <summary>
    /// A step that follows a step (DESIGN.md 90): its foot swings through this much of the word before, up
    /// to <see cref="WalkSeconds"/>. In a walk each foot is in the air about 40% of a stride of two steps,
    /// 80% of one step; the rest the two feet share the floor.
    /// </summary>
    internal const double WalkSwing = 0.8, WalkSeconds = 0.6;

    /// <summary>A word of the feet that walks: a step, or a close (`together`, `stand`) that moves one foot.</summary>
    internal static bool Walks(Seg seg) => seg.Kind is SegKinds.Step or SegKinds.Together && seg.TurnDeg == 0 && !seg.Stance && seg.Ease != "sharp";

    /// <summary>
    /// A jump comes down on its beat. Before it — the bend and the air — it has this much of the
    /// word before (of no more than so many seconds of it), and after it, for the knees to
    /// give, the rest of as much of its own time: two jumps one after the other just fit.
    /// </summary>
    private const double JumpSeconds = 1.0, JumpBefore = 0.8;
    /// <summary>The most a jump's written height (`jump.up(0.6m)`) says, metres.</summary>
    private const double MaxRise = 0.6;

    /// <summary>
    /// Where the walk is. Channels are the parts of the body the enclosing track may write (a
    /// definition used in a track does only that track's share); Priority says who wins where
    /// two events want the same part: the narrower track, then the later row of an `&`.
    /// </summary>
    private sealed record Ctx(
        DancerSpec Dancer,
        MotionIr? Clip,
        Dictionary<string, List<Raw>> Sink,
        string[] Channels,
        string TrackName,
        int[] Priority,
        double Origin,
        bool Mirror = false,
        bool Free = false,
        double Scale = 1,
        int Depth = 0,
        bool CheckBars = false,
        bool Stance = false,
        double? ForcedLength = null,
        string? EaseOverride = null,
        TextSpan? Src = null,
        double Since = double.NegativeInfinity,    // where the word before the next one in the row begins: the next sets out no earlier
        bool After = false,                        // done again by a `%`, the first word has another word before it than where it was written: Since is that one's
        (int Group, int Row)[]? Rows = null,       // the `&` groups the walk is inside, and the row of each
        string? Within = null);                    // the pose or move being laid out (`move run`): its words say what is wrong at themselves (DESIGN.md 123.5)

    private readonly List<Diagnostic> _diagnostics = [];
    private readonly HashSet<(string, int, int)> _reported = [];
    private int _mute;
    private string _playing = "";   // the section being bound
    private int _verse = 1;   // which play of its section, in this score, is being bound: what a `verse N` asks
    private int _order;
    private int _groups;   // the `&` groups bound so far: each has a number of its own
    private double _inner = double.NaN;   // set by a move just bound: where the last word inside it begins (NaN: it is one word)
    private readonly List<(MarkIr Mark, List<(string Channel, Raw Raw)> Raws)> _marks = [];   // of the dancer being bound

    private string _title = "";
    private double _tempo = 90;
    private int _beatsPerBar = 4, _beatUnit = 4, _fps = 30;
    private double _life = 1;
    private string? _music, _musicScore;
    private SyntaxNode? _musicNode, _timeNode;
    private bool _tempoWritten, _scoreTempo;    // _scoreTempo: by the score itself
    private SongInfo? _song;                    // read, and without error
    private IReadOnlyList<string>? _songOrder;  // what the file's own form plays, when it is danced to a song
    private ICollection<string>? _formNames;    // the names a form may use; null for this file's sections
    private bool _anyFormName;

    /// <summary>
    /// The time is the song's: when the song is named and could not be read, how long a bar is
    /// is not known, and the bar lines are not held against a guess.
    /// </summary>
    private bool BarsKnown => _music is null || _song is not null;

    private List<TempoIr> _tempos = [];   // of the clip: more than one only from a song
    private List<MeterIr> _meters = [];
    private double _songShift = double.NaN;   // a walk's time plus this is the beat of the song; NaN when it is nowhere in it
    private double _unitTempo = 90;           // what seconds and frames are counted at

    /// <summary>
    /// Says where in the song the rows walked next are: <paramref name="songBeat"/> is where
    /// their section's dance begins, <paramref name="walkStart"/> the walk's own time there.
    /// Their bars are then the song's bars at that place, and their seconds and frames are
    /// counted at the tempo the section begins in (a change of tempo inside the section does
    /// not recount them). Null: nowhere — a file with one tempo and one time, or a definition.
    /// </summary>
    private void Place(double? songBeat, double walkStart = 0)
    {
        _songShift = songBeat is { } beat ? beat - walkStart : double.NaN;
        double tempo = songBeat is { } at ? TempoMap.BpmAt(_tempos, at) : _tempo;
        if (tempo != _unitTempo)
            _natural.Clear();   // the length of a move that counts in seconds is the tempo's
        _unitTempo = tempo;
    }

    /// <summary>The time a bar is in. A definition is written without a place: its bars are the first time's.</summary>
    private MeterIr MeterAt(Ctx ctx, double time) =>
        ctx.Depth > 0 || double.IsNaN(_songShift) ? _meters[0] : Bars.MeterAt(_meters, time + _songShift);
    private readonly Dictionary<string, string> _figures = [];           // id -> label
    private readonly List<SyntaxNode> _dancerNodes = [];
    private readonly Dictionary<string, SyntaxNode> _defs = [];
    private readonly Dictionary<string, SyntaxNode> _sections = [];
    private readonly List<string> _sectionOrder = [];
    /// <summary>The formations (DESIGN.md 132): for each, where each dancer it names stands, as a dancer's `at`.</summary>
    private readonly Dictionary<string, Dictionary<string, (double X, double Z)>> _formations = [];

    /// <summary>
    /// The lines a section begins with. Its tempo is in force from where it is played until a
    /// section that writes another is played; its time is its own (a section that writes none
    /// is in the file's, whatever is played before it); its upbeat is how many beats a row
    /// of it may begin before its first bar line, over the end of whatever is played before it.
    /// </summary>
    private sealed record SectionHead(TempoSpec? Tempo, (int Beats, int Unit)? Time, double Upbeat, SyntaxNode? UpbeatNode);

    /// <summary>
    /// A tempo as it is written, the same wherever it is written: `tempo 120` (Count, in beats),
    /// `tempo 4. = 60` (Count of the Note: a dotted crotchet), `tempo 80%` (Ratio, of the tempo
    /// there would be without the line; Count is then null). What a beat is, and what the tempo
    /// would have been, are only known where it is played: <see cref="Resolve"/>.
    /// A form's percentage before a section that writes a tempo is both: the section's Count, times the Ratio.
    /// </summary>
    private sealed record TempoSpec(double? Count, (int Unit, bool Dotted)? Note, double Ratio, SyntaxNode Node);

    private TempoSpec? _fileSpec, _scoreSpec;        // the `tempo` at the top of the file, and the score's own

    /// <summary>`tempo N`, `tempo N%` or `tempo NOTE = N`, wherever a tempo is written.</summary>
    private TempoSpec? ReadTempo(SyntaxNode line)
    {
        var numbers = Tokens(line, SyntaxKind.Number);
        if (Tokens(line, SyntaxKind.EqualsSign).Count > 0)
        {
            if (numbers.Count != 2)
                return null;
            double unit = Number(numbers[0]), count = Number(numbers[1]);
            if (unit is not (1 or 2 or 4 or 8 or 16 or 32 or 64))
                Error("SH1001", numbers[0].Span, "The note a tempo counts is 2 (a minim), 4 (a crotchet), 8 (a quaver) …, with a dot for a dotted one: tempo 4 = 120, tempo 4. = 60.");
            else if (!(count > 0))
                Error("SH1001", numbers[1].Span, "The tempo is how many of that note there are in a minute: tempo 4. = 60.");
            else
                return new TempoSpec(count, ((int)unit, Tokens(line, SyntaxKind.Dot).Count > 0), 1, line);
            return null;
        }
        if (numbers.Count != 1)
            return null;
        double value = Number(numbers[0]);
        if (Tokens(line, SyntaxKind.Percent).Count > 0)
        {
            if (value > 0)
                return new TempoSpec(null, null, value / 100, line);
            Error("SH1001", numbers[0].Span, "A tempo in per cent is more than none: tempo 50% is half as fast, tempo 110% a little faster.");
            return null;
        }
        if (value is < 10 or > 400)
        {
            Error("SH1001", numbers[0].Span, "The tempo is in beats per minute, from 10 to 400.");
            return null;
        }
        return new TempoSpec(value, null, 1, line);
    }

    /// <summary>
    /// The beats a minute of a tempo where it is played: <paramref name="inherited"/> is the
    /// tempo there would be without it, <paramref name="beatUnit"/> the note a beat is there,
    /// <paramref name="faster"/> how much faster the score plays everything that is written.
    /// </summary>
    private double Resolve(TempoSpec spec, double inherited, int beatUnit, double faster = 1)
    {
        double bpm = spec.Count is { } count
            ? count * (spec.Note is { } note ? (double)beatUnit / note.Unit * (note.Dotted ? 1.5 : 1) : 1) * faster
            : inherited;
        bpm *= spec.Ratio;
        double written = bpm / faster;
        if ((spec.Note is not null || spec.Ratio != 1) && written is < 10 or > 400)
        {
            Error("SH1001", spec.Node.Span, $"This comes to {Format(written)} beats a minute here; a tempo is from 10 to 400.");
            return Math.Clamp(written, 10, 400) * faster;
        }
        return bpm;
    }

    /// <summary>
    /// The tempo the score begins at, from what the top of the file and the score write.
    /// <paramref name="song"/>: the tempo of the song it is danced to, which is what there is when nothing is written.
    /// </summary>
    private void SettleTempo(double? song, int beatUnit)
    {
        double file = song ?? 90;
        if (_fileSpec is { Count: null } && song is null)
        {
            if (_music is null)
                Error("SH1038", _fileSpec.Node.Span, "A tempo in per cent is of the tempo there would be without it, and at the top of a file without a song there is none. Write the beats a minute: tempo 120");
        }
        else if (_fileSpec is { } top)
        {
            file = Resolve(top, file, beatUnit);
        }
        _fileTempo = file;
        _tempo = _scoreSpec is { } own ? Resolve(own, file, beatUnit) : file;
        _tempoWritten = _fileSpec is not null || _scoreSpec is not null;
        _scoreTempo = _scoreSpec is not null;
    }
    private readonly Dictionary<string, SectionHead> _heads = [];
    private double _fileTempo = 90;                  // the tempo at the top of the file: a score's own is so much faster or slower
    private bool _probing;                           // a row is walked only to see how long its first bar is
    private double _firstBar = double.NaN;
    private double _upbeatEnd = double.NaN;          // the walk's time at the first bar line of a row that begins with the upbeat
    private readonly Dictionary<string, SyntaxNode> _forms = [];
    private readonly Dictionary<string, SyntaxNode> _scores = [];
    private readonly Dictionary<string, double> _natural = [];
    private readonly HashSet<string> _expanding = [];
    private readonly Dictionary<string, double> _sectionLength = [];
    private List<DancerSpec> _active = [];

    private static readonly DancerSpec Nobody = new();
    private static readonly List<SyntaxNode> NoAnnotations = [];   // never added to

    private void Report(string code, DiagnosticSeverity severity, TextSpan span, string message)
    {
        // A section played twice, or danced by two dancers, is bound twice; say each thing once.
        if (_mute == 0 && _reported.Add((code, span.Start, span.Length)))
            _diagnostics.Add(new Diagnostic(code, severity, span, message));
    }

    private void Error(string code, TextSpan span, string message) => Report(code, DiagnosticSeverity.Error, span, message);

    private static double Number(SyntaxToken token) => double.Parse(token.Text, CultureInfo.InvariantCulture);

    /// <summary>One word of a target and the bracket after it, if any: how far that word goes (`left(30)`, `bent(40)`, `elbow(side.up)`).</summary>
    private readonly record struct Part(SyntaxToken Word, SyntaxNode? Bracket)
    {
        public string Text => Word.Text;
        /// <summary>The words inside the bracket, as a target of their own (`elbow(side.up)`), or none.</summary>
        public List<Part> Inner => Bracket?.Child(SyntaxKind.Target) is { } target ? Parts(target) : [];
    }

    private static List<Part> Parts(SyntaxNode? target)
    {
        var parts = new List<Part>();
        if (target is null)
            return parts;
        foreach (var child in target.Children())
        {
            if (child is SyntaxToken { Kind: SyntaxKind.Identifier or SyntaxKind.Number, IsMissing: false } token)
                parts.Add(new Part(token, null));
            else if (child is SyntaxNode { Kind: SyntaxKind.Arguments } bracket && parts.Count > 0)
                parts[^1] = parts[^1] with { Bracket = bracket };
        }
        return parts;
    }

    /// <summary>
    /// The one number in a bracket, and its unit (`m`, `cm` — in metres — or none for degrees), or
    /// null with an error when the bracket holds anything else.
    /// </summary>
    private (double Value, string Unit)? BracketNumber(SyntaxNode bracket, string form)
    {
        var numbers = Tokens(bracket, SyntaxKind.Number);
        var units = Tokens(bracket, SyntaxKind.Identifier);
        if (numbers.Count != 1 || units.Count > 1 || bracket.ChildNodes().Any())
        {
            Error("SH1013", bracket.Span, form);
            return null;
        }
        string unit = units.Count == 1 ? units[0].Text : "";
        double value = Number(numbers[0]);
        return (unit == "cm" ? value / 100 : value, unit == "cm" ? "m" : unit);
    }

    /// <summary>Degrees in a bracket, from 0 to <paramref name="max"/>; no unit.</summary>
    private double? Degrees(SyntaxNode bracket, double max, string form)
    {
        if (BracketNumber(bracket, form) is not { } read)
            return null;
        if (read.Unit != "" || read.Value < 0 || read.Value > max)
        {
            Error("SH1013", bracket.Span, form);
            return null;
        }
        return read.Value;
    }

    /// <summary>Metres in a bracket, written with their unit: `0.4m`, `30cm`.</summary>
    private double? Metres(SyntaxNode bracket, string form)
    {
        if (BracketNumber(bracket, form) is not { } read)
            return null;
        if (read.Unit != "m" || read.Value < 0)
        {
            Error("SH1013", bracket.Span, form);
            return null;
        }
        return read.Value;
    }

    private static List<SyntaxToken> Tokens(SyntaxNode node, SyntaxKind kind)
    {
        var found = new List<SyntaxToken>();
        var tokens = node.ChildTokens();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == kind && !tokens[i].IsMissing)
                found.Add(tokens[i]);
        }
        return found;
    }

    private static string Hint(string name, IEnumerable<string> candidates) =>
        Vocabulary.Nearest(name, candidates) is { } nearest ? $" Did you mean '{nearest}'?" : "";

    private static string Format(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- the file as a whole

    /// <summary>
    /// The sections a form plays, in order, its repeats written out: `|: A :|` twice, `|: A :|*N`
    /// N times, `|: A [1. B] :| [2. C]` as A B A C (the same signs as a Lily# form).
    /// </summary>
    private List<Play> Plays(SyntaxNode form)
    {
        var plays = new List<Play>();
        List<Play>? body = null;        // of the repeat that is open
        SyntaxNode? open = null;
        bool closed = false;            // its ':|' has been read: only further endings still belong to it
        int? times = null;
        var endings = new List<(int From, int To, List<Play> Names)>();
        // A `tempo` or a `time` written in the form waits for the name after it.
        TempoSpec? tempo = null;
        (int, int)? time = null;
        SyntaxNode? waiting = null;

        List<Play> Names(IEnumerable<SyntaxNode> items)
        {
            var names = new List<Play>();
            foreach (var item in items)
            {
                if (item.Kind == SyntaxKind.FormChange)
                {
                    string word = item.ChildTokens().First().Text;
                    if (_music is not null)
                        Error("SH1035", item.Span, $"The {word} is the song's: a form over a song's sections does not write it. Take it out (a score's own 'tempo N' or 'tempo N%' plays the whole song faster or slower).");
                    else
                        ReadChange(item, ref tempo, ref time);
                    waiting = item;
                    continue;
                }
                if (item.Token(SyntaxKind.Identifier) is not { } name)
                    continue;
                if (item.Token(SyntaxKind.Star) is { } star)
                    Error("SH1025", star.Span, $"A section is repeated with repeat signs: |: {name.Text} :|*{item.Token(SyntaxKind.Number)?.Text ?? "N"}");
                var known = _formNames ?? _sections.Keys;
                if (_anyFormName || known.Contains(name.Text))
                    names.Add(new Play(name.Text, tempo is null && time is null ? null : new SectionHead(tempo, time, 0, null)));
                else
                    Error("SH1005", name.Span, $"{(_formNames is null ? "No section is" : "The song has no section")} named '{name.Text}'.{Hint(name.Text, known)}");
                (tempo, time, waiting) = (null, null, null);
            }
            return names;
        }

        void Finish()
        {
            if (body is null)
                return;
            if (endings.Count == 0)
            {
                for (int i = 0; i < (times ?? 2); i++)
                    plays.AddRange(body);
            }
            else
            {
                if (times is not null)
                    Error("SH1025", open!.Span, "With endings the passes are numbered ([1. A] :| [2. B]); ':|*N' cannot stand beside them.");
                for (int pass = 1; pass <= Math.Min(endings.Max(e => e.To), 999); pass++)
                {
                    plays.AddRange(body);
                    var mine = endings.Where(e => e.From <= pass && pass <= e.To).ToList();
                    if (mine.Count != 1)
                        Error("SH1025", open!.Span, $"Pass {pass} of this repeat needs exactly one ending: |: A [1. B] :| [2. C]");
                    if (mine.Count > 0)
                        plays.AddRange(mine[0].Names);
                }
            }
            (body, open, closed, times) = (null, null, false, null);
            endings.Clear();
        }

        foreach (var node in form.ChildNodes())
        {
            switch (node.Kind)
            {
                case SyntaxKind.FormItem or SyntaxKind.FormChange:
                    if (closed)
                        Finish();
                    (body ?? plays).AddRange(Names([node]));
                    break;

                case SyntaxKind.FormEnding:
                    var numbers = node.ChildTokens().Where(t => t.Kind == SyntaxKind.Number && !t.IsMissing).ToList();
                    var names = Names(node.ChildNodes().Where(n => n.Kind is SyntaxKind.FormItem or SyntaxKind.FormChange));
                    if (body is null)
                    {
                        Error("SH1025", node.Span, "An ending belongs to a repeat: |: A [1. B] :| [2. C]");
                        plays.AddRange(names);
                    }
                    else if (numbers.Count > 0)
                    {
                        int from = (int)Math.Abs(Number(numbers[0])), to = numbers.Count > 1 ? (int)Math.Abs(Number(numbers[1])) : from;
                        endings.Add((from, Math.Max(from, to), names));
                    }
                    break;

                case SyntaxKind.FormSign:
                    bool opens = node.ChildTokens().First().Kind == SyntaxKind.Bar;
                    if (opens)
                    {
                        if (closed)
                            Finish();
                        if (body is not null)
                            Error("SH1025", node.Span, "A repeat cannot be opened inside another: close the first with ':|'.");
                        else
                            (body, open) = ([], node);
                        break;
                    }
                    if (body is null)
                    {
                        Error("SH1025", node.Span, "':|' closes a repeat that '|:' opened: |: A :|");
                        break;
                    }
                    closed = true;
                    if (node.Token(SyntaxKind.Number) is { } count)
                        times = (int)Math.Clamp(Number(count), 1, 999);
                    if (Tokens(node, SyntaxKind.Colon).Count == 2)   // :|: closes one and opens the next
                    {
                        Finish();
                        (body, open) = ([], node);
                    }
                    break;
            }
        }
        if (body is not null && !closed)
        {
            Error("SH1025", open!.Span, "This '|:' is never closed with ':|'.");
            plays.AddRange(body);
        }
        else
        {
            Finish();
        }
        if (waiting is not null)
            Error("SH1037", waiting.Span, $"A '{waiting.ChildTokens().First().Text}' in a form is for the section named after it, and none is: form {{ A tempo 132 B }}");
        return plays;
    }

    /// <summary>
    /// One section played by a form. Set: the tempo and the time the form writes before its name,
    /// which it is played in this time whatever the section writes itself.
    /// </summary>
    private sealed record Play(string Name, SectionHead? Set = null);

    public (ScoreIr, List<Diagnostic>) Run()
    {
        Collect();

        var result = new ScoreIr { Name = scoreName ?? "" };

        string? formName = null;
        var cast = new List<SyntaxToken>();
        var attributes = new HashSet<string>();
        SyntaxNode? scoreNode = null;
        // A file of parts — poses and moves, for files that bring it in with `using` — writes nothing out itself.
        bool parts = _defs.Count > 0 && _figures.Count == 0 && _dancerNodes.Count == 0 && _sections.Count == 0 && _forms.Count == 0;
        if (scoreName is null)
        {
            string who = _dancerNodes.Select(d => d.Token(SyntaxKind.Identifier, 1)?.Text).FirstOrDefault(n => n is not null) ?? "NAME";
            if (!parts)
                Error("SH1030", new TextSpan(tree.Text.Length, 0),
                    $"A file needs a score: what is written out, and who dances in it. Add: score {{ dancer {who} }}");
        }
        else if (_scores.TryGetValue(scoreName, out scoreNode))
        {
            BindScore(scoreNode, ref formName, cast, attributes);
        }
        else
        {
            Error("SH1005", new TextSpan(0, 0), $"No score is named '{scoreName}'.{Hint(scoreName, _scores.Keys)}");
        }

        // The song first: its tempo is what seconds and frames are counted by.
        var form = formName is not null ? _forms.GetValueOrDefault(formName) : _forms.GetValueOrDefault("");
        SettleTempo(null, _beatUnit);
        ReadSong(form);
        if (_tempos.Count == 0 || _tempos[0].Beat > 0)
            _tempos.Insert(0, new TempoIr(0, _tempo));
        if (_meters.Count == 0 || _meters[0].Beat > 0)
            _meters.Insert(0, new MeterIr(0, _beatsPerBar, _beatUnit));
        Place(null);

        var dancers = BuildDancers();
        foreach (var name in cast.Where(c => !dancers.Any(d => d.Id == c.Text)))
            Error("SH1005", name.Span, $"No dancer is named '{name.Text}'.{Hint(name.Text, dancers.Select(d => d.Id))}");
        _active = dancers.Where(d => cast.Any(c => c.Text == d.Id)).ToList();
        foreach (var definition in _defs)
            CheckDefinition(definition.Key, definition.Value);
        foreach (var section in _sections.Values)
            CheckSection(section);

        // One score is one movement: what its form plays (or its song), danced by whom it lists.
        if (scoreNode is not null)
        {
            var keyword = scoreNode.ChildTokens().First();
            List<(string Name, double? Beats, double Pickup, SectionHead? Set)>? plays =
                _song is not null ? _song.Plays.Select(p => (p.Name, (double?)p.Beats, p.Pickup, (SectionHead?)null)).ToList()   // the song, every section for as long as it plays it
                : form is not null ? Plays(form).Select(Own).ToList()
                : _music is not null ? _sectionOrder.Select(n => Own(new Play(n))).ToList()                    // the song could not be read: the sections as they are written
                : null;
            if (cast.Count == 0)
            {
                string who = dancers.Count > 0 ? dancers[0].Id : "NAME";
                Error("SH1031", keyword.Span, $"A score lists who dances in it: score {(scoreName == "" ? "" : scoreName + " ")}{{ dancer {who} }}");
            }
            if (plays is null)
            {
                Error("SH1032", keyword.Span, formName is null && _forms.Count > 0
                    ? $"This score plays the unnamed form, and the file has none. Name one of its forms: form {_forms.Keys.First()}"
                    : $"A score plays a form, and the file has none. Write the order of the sections: form {{ {string.Join(' ', _sectionOrder)} }}");
            }
            else
            {
                var clip = NewClip(scoreName ?? "");
                clip.Loop = attributes.Contains("loop");
                clip.Inplace = attributes.Contains("inPlace");
                BindClip(clip, plays);
                result.Clips.Add(clip);
            }
        }

        foreach (var (name, definition) in _defs)
        {
            if (definition.Kind == SyntaxKind.MoveDecl)
                result.MoveLengths[name] = Natural(name);
            else
                result.Poses.Add(name);
        }

        return (result, _diagnostics);
    }

    /// <summary>
    /// The syllables a dancer sings (`sings melody`), from what the song says its singers sing, each with
    /// the shape of the mouth: in the song's beats, which are the clip's (DESIGN.md 99). Null for none.
    /// </summary>
    private List<SyllableIr>? Sung(DancerSpec dancer)
    {
        if (dancer.Sings is not { } part)
            return null;
        var span = dancer.SingsSpan;
        if (_music is null)
        {
            Error("SH1908", span, "sings names a part of the song the dance is danced to, and this score is danced to none: music \"song.lys\"");
            return null;
        }
        if (_song is null)
            return null;   // the song could not be read: the music line says why
        if (_song.Sung is not { } sung)
        {
            Report("SH1909", DiagnosticSeverity.Info, span, "The Lily# that read the song does not say what is sung, so the mouth stays shut. Update the Lily# extension.");
            return null;
        }
        // Two singers on one part sing the same notes: the first one is followed.
        var line = sung.FirstOrDefault(s => s.Part == part);
        if (line is null)
        {
            var parts = sung.Select(s => s.Part).Distinct().ToList();
            Report("SH1908", DiagnosticSeverity.Warning, span, parts.Count == 0
                ? $"Nobody sings in '{_music}', so the mouth stays shut. A singer line in the song gives a part words to sing: singer on melody"
                : $"No singer of '{_music}' sings a part named '{part}', so the mouth stays shut. Sung: {string.Join(", ", parts)}.{Hint(part, parts)}");
            return null;
        }
        var syllables = new List<SyllableIr>();
        string previous = "nn";
        foreach (var (beat, beats, text) in line.Read().OrderBy(s => s.Beat))
        {
            previous = Shosa.Core.Motion.Mouth.Vowel(text) ?? previous;   // ー holds the shape before it
            syllables.Add(new SyllableIr(beat, beats, text, previous));
        }
        return syllables;
    }

    private MotionIr NewClip(string name) => new()
    {
        Name = name,
        Title = _title,
        Tempo = _tempo,
        BeatsPerBar = _beatsPerBar,
        BeatUnit = _beatUnit,
        Tempos = [.. _tempos],
        Meters = [.. _meters],
        Fps = _fps,
        Life = _life,
        Music = _music is null || _song is null ? null : new MusicIr(_music, _musicScore, _songOrder, _tempoWritten ? _tempo : null, _tempoWritten ? null : _song.Recording),
    };

    private void Collect()
    {
        var formations = new List<SyntaxNode>();
        foreach (var item in tree.Root.ChildNodes())
        {
            var name = item.Token(SyntaxKind.Identifier, 1);
            switch (item.Kind)
            {
                case SyntaxKind.Header:
                    BindHeader(item);
                    break;

                case SyntaxKind.FigureDecl:
                    // A role's name stands where words of the language do (`turn.b`, `b.hand`): it cannot be one.
                    if (name is not null && Vocabulary.Reserved.Contains(name.Text))
                        Error("SH1003", name.Span, $"'{name.Text}' is a word of the language: a role takes another name (lead, partner, hero).");
                    else if (name is not null && !_figures.TryAdd(name.Text, name.Text))
                        Error("SH1003", name.Span, $"A role named '{name.Text}' is already declared above.");
                    break;

                case SyntaxKind.DancerDecl:
                    _dancerNodes.Add(item);
                    break;

                case SyntaxKind.PoseDecl or SyntaxKind.MoveDecl:
                    if (name is null)
                        break;
                    if (Vocabulary.Reserved.Contains(name.Text))
                        Error("SH1005", name.Span, $"'{name.Text}' is a word of the language; a definition needs a name of its own.");
                    else if (!_defs.TryAdd(name.Text, item))
                        Error("SH1005", name.Span, $"'{name.Text}' is already defined above.");
                    break;

                case SyntaxKind.SectionDecl:
                    if (name is null)
                        break;
                    if (_sections.TryAdd(name.Text, item))
                    {
                        _sectionOrder.Add(name.Text);
                        _heads[name.Text] = ReadHead(item);
                    }
                    else
                        Error("SH1005", name.Span, $"A section named '{name.Text}' is already written above.");
                    foreach (var attribute in Tokens(item, SyntaxKind.Identifier).Skip(2))
                    {
                        Error("SH1024", attribute.Span, attribute.Text is "loop" or "inPlace"
                            ? $"'{attribute.Text}' is said of what is written out, so it goes in the score: score {{ dancer NAME  {attribute.Text} }}"
                            : $"After a section's name comes its '{{'; '{attribute.Text}' does not belong here.");
                    }
                    break;

                case SyntaxKind.FormDecl:
                    if (!_forms.TryAdd(name?.Text ?? "", item))
                        Error("SH1005", (name ?? item.ChildTokens().First()).Span,
                            name is null ? "There is already a form above; give this one a name: form short { ... }" : $"A form named '{name.Text}' is already written above.");
                    break;

                case SyntaxKind.ScoreDecl:
                    if (!_scores.TryAdd(name?.Text ?? "", item))
                        Error("SH1005", (name ?? item.ChildTokens().First()).Span,
                            name is null ? "There is already a score above; give this one a name: score practice { ... }" : $"A score named '{name.Text}' is already written above.");
                    break;

                case SyntaxKind.FormationDecl:
                    formations.Add(item);
                    break;
            }
        }

        // The formations (DESIGN.md 132), once every dancer's name is known: where each dancer stands in each.
        var dancerNames = _dancerNodes.Select(d => Tokens(d, SyntaxKind.Identifier)).Where(w => w.Count >= 2).Select(w => w[1].Text).ToHashSet();
        foreach (var item in formations)
        {
            if (item.Token(SyntaxKind.Identifier, 1) is not { IsMissing: false } name)
                continue;
            var places = new Dictionary<string, (double X, double Z)>();
            if (Vocabulary.Reserved.Contains(name.Text) || name.Text == Vocabulary.Home || Vocabulary.Has(Vocabulary.GoWords, name.Text))
                Error("SH1045", name.Span, name.Text == Vocabulary.Home
                    ? "'home' is the formation every file has (each dancer at its own `at`): a formation takes another name (line, vee, circle)."
                    : $"'{name.Text}' is a word of the language: a formation takes another name (line, vee, circle).");
            else if (_figures.ContainsKey(name.Text))
                Error("SH1045", name.Span, $"'{name.Text}' is a role: go.{name.Text} walks up to its dancer (DESIGN.md 151). A formation takes another name (line, vee, circle).");
            else if (!_formations.TryAdd(name.Text, places))
                Error("SH1045", name.Span, $"A formation named '{name.Text}' is already written above.");
            foreach (var place in item.ChildNodes(SyntaxKind.FormationPlace))
            {
                var tokens = place.ChildTokens().Where(t => !t.IsMissing).ToList();
                var who = tokens[0];
                var numbers = tokens.Where(t => t.Kind == SyntaxKind.Number).ToList();
                if (!dancerNames.Contains(who.Text))
                    Error("SH1045", who.Span, $"No dancer is named '{who.Text}': a formation says where each dancer stands, `{(dancerNames.FirstOrDefault() ?? "alice")} at 1.5 0`.{Hint(who.Text, dancerNames)}");
                else if (numbers.Count != 2 || tokens.Count != 4 || tokens[1].Text != "at")
                    Error("SH1045", place.Span, $"A place in a formation is the dancer, `at`, and two numbers in metres, as on a dancer's line: {who.Text} at 1.5 0 (x to stage left, z toward the audience).");
                else if (!places.TryAdd(who.Text, (Number(numbers[0]), Number(numbers[1]))))
                    Error("SH1045", who.Span, $"{who.Text} already has a place in this formation.");
            }
        }
    }

    private SectionHead ReadHead(SyntaxNode section)
    {
        TempoSpec? tempo = null;
        (int, int)? time = null;
        double upbeat = 0;
        SyntaxNode? upbeatNode = null;
        bool late = false;
        foreach (var child in section.ChildNodes())
        {
            if (child.Kind != SyntaxKind.SectionItem)
            {
                late = true;
                continue;
            }
            var numbers = Tokens(child, SyntaxKind.Number);
            switch (child.ChildTokens().First().Text)
            {
                case "tempo" or "time":
                    ReadChange(child, ref tempo, ref time);
                    break;

                case "upbeat" when numbers.Count >= 1:
                    double length = Number(numbers[0]) / (numbers.Count > 1 ? Number(numbers[1]) : 1);
                    if (late)
                        Error("SH1036", child.Span, "The upbeat is said where the section begins, before its first block: section A { upbeat 1  solo { ... } }");
                    else if (!(length > 0) || double.IsInfinity(length))
                        Error("SH1036", child.Span, "An upbeat is a number of beats, more than none and less than a bar: upbeat 1, upbeat 1/2.");
                    else
                        (upbeat, upbeatNode) = (length, child);
                    break;
            }
        }
        return new SectionHead(tempo, time, upbeat, upbeatNode);
    }

    /// <summary>`tempo N` or `time N/N`, at the start of a section or before a name in a form.</summary>
    private void ReadChange(SyntaxNode line, ref TempoSpec? tempo, ref (int, int)? time)
    {
        var numbers = Tokens(line, SyntaxKind.Number);
        if (line.ChildTokens().First().Text == "tempo")
        {
            tempo = ReadTempo(line) ?? tempo;
        }
        else if (numbers.Count == 2)
        {
            double beats = Number(numbers[0]), unit = Number(numbers[1]);
            if (beats < 1 || beats != Math.Floor(beats) || unit < 1 || unit != Math.Floor(unit))
                Error("SH1001", line.Span, "The time is written as two whole numbers: time 4/4, time 3/4.");
            else
                time = ((int)beats, (int)unit);
        }
    }

    /// <summary>The beats of a section's upbeat where a bar has <paramref name="perBar"/>; none if it is not shorter than that.</summary>
    private double UpbeatOf(string name, int perBar) =>
        _heads.TryGetValue(name, out var head) && head.Upbeat < perBar - Epsilon ? head.Upbeat : 0;

    /// <summary>
    /// Whether a row begins with its section's upbeat: its first bar line closes a bar of just
    /// that many beats. Any other row begins at the section's first bar line.
    /// </summary>
    private bool BeginsWithUpbeat(SyntaxNode track, string[] channels, string trackName, double upbeat, double start)
    {
        if (upbeat <= Epsilon)
            return false;
        (_probing, _firstBar) = (true, double.NaN);
        _mute++;
        double time = start, bar = start;
        Walk(track, new Ctx(Nobody, null, [], channels, trackName, [0], 0, Free: true), ref time, ref bar);
        _mute--;
        _probing = false;
        return Math.Abs(_firstBar - upbeat) < Epsilon;
    }

    /// <summary>The tempo and the time there are once <paramref name="head"/> has written its own over <paramref name="from"/>.</summary>
    private (double Bpm, MeterIr Meter) Under((double Bpm, MeterIr Meter) from, SectionHead? head, double faster)
    {
        if (head is null)
            return from;
        var (bpm, meter) = from;
        if (head.Time is { } time)
        {
            // What a beat is may change with the time (4/4 to 6/8): the music goes on as fast as it went.
            bpm = bpm * time.Unit / meter.BeatUnit;
            meter = meter with { BeatsPerBar = time.Beats, BeatUnit = time.Unit };
        }
        if (head.Tempo is { } written)
            bpm = Resolve(written, bpm, meter.BeatUnit, faster);
        return (Math.Round(bpm, 3), meter);
    }

    /// <summary>
    /// Where a section begins: the tempo goes on from what was played before it, and the time is
    /// the file's again — a section's bars are written in one time, wherever it is played. The
    /// music keeps its speed where that changes what a beat is.
    /// </summary>
    private (double Bpm, MeterIr Meter) Fresh((double Bpm, MeterIr Meter) from) =>
        (Math.Round(from.Bpm * _beatUnit / from.Meter.BeatUnit, 3), from.Meter with { BeatsPerBar = _beatsPerBar, BeatUnit = _beatUnit });
    private void Put(double beat, (double Bpm, MeterIr Meter) at)
    {
        _meters.RemoveAll(m => m.Beat >= beat - Epsilon);
        if (_meters.Count == 0 || _meters[^1].BeatsPerBar != at.Meter.BeatsPerBar || _meters[^1].BeatUnit != at.Meter.BeatUnit)
            _meters.Add(at.Meter with { Beat = beat });
        _tempos.RemoveAll(t => t.Beat >= beat - Epsilon);
        if (_tempos.Count == 0 || _tempos[^1].Bpm != at.Bpm)
            _tempos.Add(new TempoIr(beat, at.Bpm));
    }

    private void BindHeader(SyntaxNode header)
    {
        var keyword = header.ChildTokens().First();
        var numbers = Tokens(header, SyntaxKind.Number);
        switch (keyword.Text)
        {
            case "title":
                if (header.Token(SyntaxKind.String) is { } title)
                    _title = title.Text.Trim('"');
                break;
            case "music":
                SetMusic(header, header.ChildTokens().Where(t => !t.IsMissing).Skip(1).ToList());
                break;
            case "tempo":
                _fileSpec = ReadTempo(header) ?? _fileSpec;
                break;
            case "fps":
                if (numbers.Count == 1)
                {
                    double fps = Number(numbers[0]);
                    if (fps is < 1 or > 240 || fps != Math.Floor(fps))
                        Error("SH1001", numbers[0].Span, "The frame rate is a whole number of frames per second, from 1 to 240.");
                    else
                        _fps = (int)fps;
                }
                break;
            case "life":
                if (numbers.Count == 1)
                {
                    double life = Number(numbers[0]);
                    if (header.Token(SyntaxKind.Percent) is null)
                        Error("SH1001", numbers[0].Span, $"Life is said in percent: life {numbers[0].Text}% (0% none, 100% as Shosa has it, up to 200%).");
                    else if (life is < 0 or > 200)
                        Error("SH1001", numbers[0].Span, "Life goes from 0% (none: the body moves only as written) to 200% (twice as Shosa has it).");
                    else
                        _life = life / 100;
                }
                break;
            case "time":
                if (numbers.Count == 2)
                {
                    double beats = Number(numbers[0]), unit = Number(numbers[1]);
                    if (beats < 1 || beats != Math.Floor(beats) || unit < 1 || unit != Math.Floor(unit))
                    {
                        Error("SH1001", header.Span, "The time is written as two whole numbers: time 4/4, time 3/4.");
                    }
                    else
                    {
                        _beatsPerBar = (int)beats;
                        _beatUnit = (int)unit;
                    }
                    _timeNode = header;
                }
                break;
        }
    }

    /// <summary>music "song.lys" (score NAME)? — at the top of the file, or in a score in its place.</summary>
    private void SetMusic(SyntaxNode node, List<SyntaxToken> values)
    {
        if (values.Count == 0 || values[0].Kind != SyntaxKind.String)
            return;
        _music = values[0].Text.Trim('"');
        _musicScore = values.Count >= 3 && values[1].Text == "score" ? values[2].Text : null;
        _musicNode = node;
    }

    /// <summary>
    /// Reads the song the file is danced to and takes from it what the file does not say itself:
    /// the tempo, the time (always the song's) and, without a `form` here, the order.
    /// </summary>
    private void ReadSong(SyntaxNode? form)
    {
        if (_music is null || _musicNode is null)
            return;
        var span = _musicNode.Span;

        // A form here is an order for the song to be played in: its names are the song's.
        if (form is not null)
        {
            (_anyFormName, _mute) = (true, _mute + 1);
            _songOrder = Plays(form).Select(p => p.Name).ToList();
            (_anyFormName, _mute) = (false, _mute - 1);
        }

        var song = songs?.Invoke(_music, _musicScore, _songOrder);
        if (song is null)
        {
            Report("SH1900", DiagnosticSeverity.Info, span,
                "The song is not read here: tempo, time and form are the ones written in this file.");
            _songOrder = null;
            return;
        }
        if (song.Error is null && song.Plays.Count == 0)
            song.Error = $"'{_music}' plays no section.";
        if (song.Error is not null)
        {
            Error("SH1901", span, song.Error);
            _songOrder = null;
            return;
        }

        _song = song;
        // A song made from a recording (the file beside it, DESIGN.md 97): the dance keeps the recording's time, or says why not.
        if (song.RecordingError is { } why)
            Report("SH1906", DiagnosticSeverity.Warning, span, $"{why} The dance keeps the song's written tempo, and the preview plays its notes.");
        else if (song.Recording is { } recording && _tempoWritten)
            Report("SH1907", DiagnosticSeverity.Info, span, $"The song keeps time with its recording ({Path.GetFileName(recording.Audio)}), but this dance sets a tempo of its own: it keeps that, and the preview plays the song's notes instead of the recording.");
        if (_timeNode is not null)
            Error("SH1902", _timeNode.Span, $"The time is the song's ({song.BeatsPerBar}/{song.BeatUnit}): its bars are where they are. Take this line out.");
        (_beatsPerBar, _beatUnit) = (song.BeatsPerBar, song.BeatUnit);
        SettleTempo(Math.Clamp(song.Tempo, 10, 400), song.BeatUnit);
        // A tempo written here is the one the song begins at; where the song changes tempo, it
        // changes by the same proportion.
        double faster = song.Tempo > 0 ? _tempo / song.Tempo : 1;
        _tempos = song.Tempos.Select(t => new TempoIr(t.Beat, Math.Round(t.Bpm * faster, 3))).ToList();
        _meters = [.. song.Meters];

        if (form is not null)
        {
            _formNames = song.Sections;
            Plays(form);
        }
        foreach (string name in _sectionOrder.Where(n => !song.Sections.Contains(n)))
        {
            Report("SH1905", DiagnosticSeverity.Warning, _sections[name].Token(SyntaxKind.Identifier, 1)!.Span,
                $"The song has no section named '{name}', so this one is never danced. It has: {string.Join(", ", song.Sections)}.");
        }
    }

    private void BindScore(SyntaxNode score, ref string? formName, List<SyntaxToken> cast, HashSet<string> attributes)
    {
        foreach (var item in score.ChildNodes(SyntaxKind.ScoreItem))
        {
            var tokens = item.ChildTokens().Where(t => !t.IsMissing).ToList();
            var values = tokens.Skip(1).ToList();
            switch (tokens[0].Text)
            {
                case "form":
                    if (values.Count == 1 && _forms.ContainsKey(values[0].Text))
                        formName = values[0].Text;
                    else
                        Error("SH1005", item.Span, $"A score names one of the file's forms: form NAME.{(values.Count == 1 ? Hint(values[0].Text, _forms.Keys) : "")}");
                    break;
                case "tempo":
                    _scoreSpec = ReadTempo(item) ?? _scoreSpec;
                    break;
                case "title":
                    if (values.Count == 1 && values[0].Kind == SyntaxKind.String)
                        _title = values[0].Text.Trim('"');
                    break;
                case "music":
                    SetMusic(item, values);
                    break;
                case "dancer":
                    if (values.Count == 0)
                        Error("SH1005", item.Span, "'dancer' is followed by the name of one of the file's dancers: dancer alice");
                    cast.AddRange(values);
                    break;
                case "loop" or "inPlace":
                    attributes.Add(tokens[0].Text);
                    break;
            }
        }
    }

    private List<DancerSpec> BuildDancers()
    {
        var dancers = new List<DancerSpec>();
        var ids = new HashSet<string>();

        foreach (var node in _dancerNodes)
        {
            var words = Tokens(node, SyntaxKind.Identifier);
            if (words.Count < 2)
                continue;
            var dancer = new DancerSpec { Id = words[1].Text, Name = words[1].Text };
            if (Vocabulary.Reserved.Contains(dancer.Id))
                Error("SH1003", words[1].Span, $"'{dancer.Id}' is a word of the language: a dancer takes another name (alice, hero).");
            if (!ids.Add(dancer.Id))
            {
                Error("SH1003", words[1].Span, $"A dancer named '{dancer.Id}' is already declared above.");
                continue;
            }
            if (words.Count < 3 || words[2].Text != "humanoid")
                Error("SH1006", words.Count < 3 ? words[1].Span : words[2].Span, "A dancer names its body after its own name. The only body so far is humanoid: dancer alice humanoid");
            // The character the preview dresses the body in: dancer alice humanoid "girl.vrm".
            if (node.ChildTokens().FirstOrDefault(t => t.Kind == SyntaxKind.String && !t.IsMissing) is { } model)
            {
                string file = model.Text.Trim('"');
                if (file.Length == 0)
                    Error("SH1006", model.Span, "A character is a file in quotes: dancer alice humanoid \"girl.vrm\".");
                else if (!file.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase))
                    Error("SH1006", model.Span, $"A character is a VRM file (.vrm), not '{file}': dancer alice humanoid \"girl.vrm\".");
                else
                    dancer.Model = file;
            }

            bool on = false;
            foreach (var clause in node.ChildNodes(SyntaxKind.Clause))
            {
                var tokens = clause.ChildTokens().Where(t => !t.IsMissing).ToList();
                var values = tokens.Skip(1).ToList();
                switch (tokens[0].Text)
                {
                    case "on":
                        on = true;
                        if (values.Count == 1 && _figures.ContainsKey(values[0].Text))
                            dancer.Figure = values[0].Text;
                        else if (_figures.Count == 0)
                            Error("SH1003", clause.Span, $"'on' names the role this dancer dances, and the file declares none. Add: role {(values.Count == 1 ? values[0].Text : dancer.Id)}");
                        else
                            Error("SH1003", clause.Span, $"'on' names the role this dancer dances: on {_figures.Keys.First()}.{(values.Count == 1 ? Hint(values[0].Text, _figures.Keys) : "")}");
                        break;

                    case "at":
                        if (values.Count == 2 && values.All(v => v.Kind == SyntaxKind.Number))
                        {
                            dancer.X = Number(values[0]);
                            dancer.Z = Number(values[1]);
                        }
                        else
                        {
                            Error("SH1006", clause.Span, "A position is two numbers in metres: at 1.5 0 (x to stage left, z toward the audience).");
                        }
                        break;

                    case "facing":
                    {
                        // A way of the stage, or turned from the front: left(30) is 30 degrees to the dancer's own left.
                        var bracket = clause.Child(SyntaxKind.Arguments);
                        double? degrees = values.Count == 1 && bracket is null
                            ? values[0].Text switch
                            {
                                "front" => 0,
                                "back" => 180,
                                "stageLeft" => 90,
                                "stageRight" => -90,
                                _ => null,
                            }
                            : values is [{ Text: "left" or "right" } side] && bracket is not null
                                && Degrees(bracket, 180, "facing left(N) or right(N) turns N degrees from the front, up to 180: facing left(30).") is { } turned
                                ? (side.Text == "left" ? turned : -turned)
                                : null;
                        if (degrees is { } facing)
                            dancer.FacingDeg = facing;
                        else if (bracket is null || values is not [{ Text: "left" or "right" }])
                            Error("SH1006", clause.Span, "facing takes front, back, stageLeft, stageRight, or left(N) / right(N): N degrees turned from the front to the dancer's own left or right.");
                        break;
                    }

                    case "mirror" when values.Count == 0:
                        dancer.Mirror = true;
                        break;

                    case "free" when values.Count == 0:
                        dancer.Free = true;
                        break;

                    case "delay":
                        if (values.Count == 1 && values[0].Kind == SyntaxKind.Number && Number(values[0]) >= 0)
                            dancer.Delay = Number(values[0]);
                        else
                            Error("SH1006", clause.Span, "delay takes a number of beats: delay 2");
                        break;

                    case "in":
                        dancer.In = [];
                        foreach (var value in values)
                        {
                            if (_sections.ContainsKey(value.Text))
                                dancer.In.Add(value.Text);
                            else
                                Error("SH1005", value.Span, $"No section is named '{value.Text}'.{Hint(value.Text, _sections.Keys)}");
                        }
                        break;

                    case "sings":
                        // The part of the song whose words this body's mouth sings (DESIGN.md 99): Lily#'s name for it.
                        if (values is [{ Kind: SyntaxKind.Identifier } part])
                            (dancer.Sings, dancer.SingsSpan) = (part.Text, clause.Span);
                        else
                            Error("SH1006", clause.Span, "sings names the part of the song this dancer sings, as the song names it: sings melody");
                        break;

                    case "mic":
                        // A mic in a hand (DESIGN.md 117): at the mouth while the dancer sings, in the hand between.
                        if (values is [{ Text: "right" or "left" or "both" } hand])
                            dancer.Mic = hand.Text;
                        else
                            Error("SH1006", clause.Span, "mic takes the hand that holds it: mic right, mic left, or mic both (two hands while singing)");
                        break;

                    case "juggles":
                        // What the hands throw in a juggle track (DESIGN.md 118). How many: the pattern says.
                        if (values is [{ Text: "balls" or "clubs" or "rings" } prop])
                            (dancer.Juggles, dancer.JugglesSpan) = (prop.Text, clause.Span);
                        else
                            Error("SH1006", clause.Span, "juggles takes what the hands throw: juggles balls, juggles clubs, or juggles rings. How many is the pattern's: 3 is three");
                        break;

                    case "height":
                    {
                        // How tall the preview draws the character, to the top of its hair (DESIGN.md 115): models are made at
                        // their own heights (a child, a two-heads-tall mini); dancers side by side are matched by writing the
                        // same height, not by trying factors. Metres (`1.5m`, or a bare number like `at`) or centimetres. The movement does not change.
                        double? metres = values switch
                        {
                            [{ Kind: SyntaxKind.Number } n] => Number(n),
                            [{ Kind: SyntaxKind.Number } n, { Text: "m" }] => Number(n),
                            [{ Kind: SyntaxKind.Number } n, { Text: "cm" }] => Number(n) / 100,
                            _ => null,
                        };
                        if (metres is >= 0.1 and <= 5)
                            dancer.ModelHeight = metres;
                        else
                            Error("SH1006", clause.Span, "height takes how tall the character is drawn, to the top of its hair, from 0.1 m to 5 m: height 1.5m (or 150cm)");
                        break;
                    }

                    default:
                        Error("SH1006", tokens[0].Span,
                            $"A dancer line has no '{tokens[0].Text}'.{Hint(tokens[0].Text, ["on", "at", "facing", "mirror", "delay", "free", "in", "sings", "mic", "juggles", "height"])}");
                        break;
                }
            }
            // The hands that throw cannot hold a mic as well.
            if (dancer.Mic is not null && dancer.Juggles is not null)
                Error("SH1043", dancer.JugglesSpan, $"{dancer.Id} holds a mic, and a hand on the mic cannot throw: take out mic {dancer.Mic} or juggles {dancer.Juggles}.");

            if (!on)
                Error("SH1003", words[1].Span, $"Say which role this dancer dances: dancer {dancer.Id} humanoid on {(_figures.Count > 0 ? _figures.Keys.First() : "ROLE")}");
            // A dancer whose figure is not known still exists: a score may name it.
            dancers.Add(dancer);
        }
        return dancers;
    }

    // ---------------------------------------------------------------- checks made once

    private static string[]? ChannelsOf(string trackName) => trackName switch
    {
        "body" => Channels.All,
        "steps" => [Channels.Support],
        "height" => [Channels.Height],
        "arms" => [Channels.LeftArm, Channels.RightArm],
        "hands" => [Channels.LeftHand, Channels.RightHand],
        "legs" => [Channels.LeftLeg, Channels.RightLeg],
        Channels.LeftArm or Channels.RightArm or Channels.LeftLeg or Channels.RightLeg or Channels.Turnout or Channels.Hips or Channels.Torso or Channels.Shoulders or Channels.Head
            or Channels.LeftHand or Channels.RightHand or Channels.Face => [trackName],
        Channels.Juggle => [Channels.Juggle],
        Channels.Quality => [Channels.Quality],
        _ => null,
    };

    private string[]? TrackChannels(SyntaxNode track, bool mirror)
    {
        if (track.Token(SyntaxKind.Identifier) is not { } name)
            return null;
        var channels = ChannelsOf(name.Text);
        if (channels is null)
        {
            Error("SH1004", name.Span, $"There is no track '{name.Text}'.{Hint(name.Text, Vocabulary.Tracks.Select(w => w.Name))}");
            return null;
        }
        return mirror ? channels.Select(Channels.Mirror).ToArray() : channels;
    }

    /// <summary>A definition is checked where it is written, used or not, with a body that may do anything.</summary>
    private void CheckDefinition(string name, SyntaxNode definition)
    {
        bool isPose = definition.Kind == SyntaxKind.PoseDecl;
        _expanding.Add(name);
        foreach (var track in definition.ChildNodes(SyntaxKind.Track))
        {
            if (TrackChannels(track, false) is not { } channels)
                continue;
            if (channels is [Channels.Juggle])
            {
                Error("SH1043", track.Token(SyntaxKind.Identifier)!.Span, "A juggle track is written in a section, beside the body's rows: a pattern is already a name for a juggling move (531, (4,4)).");
                continue;
            }
            if (channels is [Channels.Quality])
            {
                Error("SH1044", track.Token(SyntaxKind.Identifier)!.Span, "A quality row is written in a section, beside the body's rows. In a pose or a move, put the mark on the words themselves (side:1@through).");
                continue;
            }
            var ctx = new Ctx(Nobody, null, [], channels, track.Token(SyntaxKind.Identifier)!.Text, [0], double.NaN, Free: true, Depth: 1);
            double time = 0, bar = 0;
            if (isPose)
            {
                var items = track.ChildNodes().ToList();
                if (items.Count != 1 || items[0].Kind != SyntaxKind.Event || items[0].Child(SyntaxKind.Duration) is not null)
                    Error("SH1023", track.Token(SyntaxKind.Identifier)!.Span, "In a pose a track holds one target and no length: arms { fwd.high@bent }. A row of events is a move.");
                if (items.FirstOrDefault(i => i.Kind == SyntaxKind.Event) is { } only)
                    BindEvent(only, ctx with { ForcedLength = 1, Stance = true }, ref time, ref bar);
            }
            else
            {
                Walk(track, ctx, ref time, ref bar);
            }
        }
        _expanding.Remove(name);
    }

    private void CheckSection(SyntaxNode section)
    {
        foreach (var child in section.ChildNodes())
        {
            var name = child.Token(SyntaxKind.Identifier);
            if (name is null)
                continue;
            if (child.Kind == SyntaxKind.SectionItem)
            {
                if (_music is not null && name.Text is "tempo" or "time")
                    Error("SH1035", child.Span, $"The {name.Text} is the song's: a file danced to a song does not write it in a section. Take this line out.");
                continue;
            }
            if (child.Kind == SyntaxKind.FigureBlock && !_figures.ContainsKey(name.Text))
            {
                Error("SH1003", name.Span, _figures.Count > 0
                    ? $"No role is named '{name.Text}'.{Hint(name.Text, _figures.Keys)}"
                    : $"No role is named '{name.Text}'. Declare it: role {name.Text}");
            }
            else if (child.Kind == SyntaxKind.Track)
            {
                Error("SH1003", name.Span,
                    _figures.ContainsKey(name.Text) ? $"The block of role '{name.Text}' holds tracks: {name.Text} {{ steps {{ ... }} }}"
                    : _figures.Count > 0 ? $"A track goes inside the block of the role that does it: {_figures.Keys.First()} {{ {name.Text} {{ ... }} }}"
                    : $"A track goes inside the block of the role that does it. Declare the role and who dances it (role hero, dancer hero humanoid on hero), then: hero {{ {name.Text} {{ ... }} }}");
            }
            else if (child.Kind == SyntaxKind.FigureBlock)
            {
                foreach (var track in child.ChildNodes(SyntaxKind.Track))
                    TrackChannels(track, false);
            }
        }
    }

    // ---------------------------------------------------------------- clips

    private IEnumerable<SyntaxNode> TracksOf(SyntaxNode section, string figure) =>
        section.ChildNodes(SyntaxKind.FigureBlock).Where(b => b.Token(SyntaxKind.Identifier)?.Text == figure).SelectMany(b => b.ChildNodes(SyntaxKind.Track))
        .Where(t => t.Token(SyntaxKind.Identifier) is { } name && ChannelsOf(name.Text) is not null);

    /// <summary>A section is as long as its longest track, whoever dances it.</summary>
    private double SectionLength(string name)
    {
        // Where it is played says how long a bar is and how many beats a second has, so its length is of that place.
        var meter = double.IsNaN(_songShift) ? _meters[0] : Bars.MeterAt(_meters, _songShift);
        string key = FormattableString.Invariant($"{name}|{meter.BeatsPerBar}|{_unitTempo}");
        if (_sectionLength.TryGetValue(key, out double known))
            return known;
        double length = 0, upbeat = UpbeatOf(name, meter.BeatsPerBar);
        _mute++;
        foreach (var track in _sections[name].DescendantNodes().Where(n => n.Kind == SyntaxKind.Track && n.Parent!.Kind != SyntaxKind.Track))
        {
            if (track.Token(SyntaxKind.Identifier) is not { } trackName || ChannelsOf(trackName.Text) is not { } channels)
                continue;
            // The upbeat is before the section: it is not a part of its length.
            double time = BeginsWithUpbeat(track, channels, trackName.Text, upbeat, 0) ? -upbeat : 0, bar = time;
            _every = double.NaN;
            Walk(track, new Ctx(Nobody, null, [], channels, trackName.Text, [0], 0, Free: true), ref time, ref bar);
            length = Math.Max(length, time);
        }
        _mute--;
        return _sectionLength[key] = length;
    }

    /// <summary>A play of one of this file's sections, as long as the section is written.</summary>
    private static (string Name, double? Beats, double Pickup, SectionHead? Set) Own(Play play) => (play.Name, null, 0, play.Set);


    /// <summary>
    /// Lays the plays out one after the other. A play with Beats is a section of the song: it
    /// lasts that long whatever is written for it here — a shorter dance stands still for the
    /// rest, a section this file does not have is stood through — and the dance of it begins
    /// after the song's upbeat (Pickup).
    /// </summary>
    private void BindClip(MotionIr clip, List<(string Name, double? Beats, double Pickup, SectionHead? Set)> plays)
    {
        double cursor = 0;
        int bar = 1;
        var starts = new List<double>();
        // Without a song the sections and the form say the tempo and the time themselves, each from where it is played.
        bool mapped = _music is null && plays.Any(p => p.Set is not null || _heads.GetValueOrDefault(p.Name) is { } h && (h.Tempo is not null || h.Time is not null));
        // A score's own tempo is the one it BEGINS at, and what it plays first may write a tempo
        // of its own: every section's tempo is as much faster or slower as that one is.
        double faster = 1;
        if (mapped && _scoreTempo)
        {
            var kept = (Bpm: _fileTempo, Meter: _meters[0] with { BeatUnit = _beatUnit });
            var begins = kept;
            foreach (var play in plays)
            {
                kept = Under(Fresh(kept), _heads.GetValueOrDefault(play.Name), 1);
                begins = Under(kept, play.Set, 1);
                // A section of no rows has no length: the next one begins the score too.
                if (!_sections.TryGetValue(play.Name, out var written) || written.DescendantNodes().Any(n => n.Kind == SyntaxKind.Track))
                    break;
            }
            faster = Resolve(_scoreSpec!, begins.Bpm, begins.Meter.BeatUnit) / begins.Bpm;
            _tempos[0] = new TempoIr(0, Math.Round(_fileTempo * faster, 3));
        }
        // The tempo a section writes at its start is in force until the next one that writes one; its
        // time is its own (Fresh). What the form writes before a name is over that for the one play,
        // and the next play is as if it had not been.
        var inForce = (_tempos[^1].Bpm, Meter: _meters[^1]);
        foreach (var (name, beats, pickup, set) in plays)
        {
            bool danced = _sections.ContainsKey(name);
            if (mapped)
            {
                inForce = Under(Fresh(inForce), _heads.GetValueOrDefault(name), faster);
                Put(cursor, Under(inForce, set, faster));
            }
            Place(beats is null && !mapped ? null : cursor + pickup);
            if (danced && _heads[name] is { UpbeatNode: { } said } early && early.Upbeat >= Bars.MeterAt(_meters, cursor + pickup).BeatsPerBar - Epsilon)
                Error("SH1036", said.Span, "An upbeat is shorter than a bar: upbeat 1, upbeat 1/2.");
            double own = danced ? SectionLength(name) : 0, length = beats ?? own;
            int bars = Bars.Count(_meters, cursor + pickup, cursor + length);
            if (danced && beats is { } whole && own > whole - pickup + Epsilon)
            {
                var first = Bars.MeterAt(_meters, cursor + pickup);
                bool oneTime = Bars.MeterAt(_meters, cursor + whole - Epsilon) == first;
                Error("SH1903", _sections[name].Token(SyntaxKind.Identifier, 1)!.Span,
                    $"Section '{name}' is {Format(own)} beats long here, and the song's {name} has {Format(whole - pickup)} "
                    + (oneTime ? $"({Format((whole - pickup) / first.BeatsPerBar)} bars of {first.BeatsPerBar}/{first.BeatUnit})." : $"({bars} bars; it changes time on the way)."));
            }
            var span = danced ? _sections[name].Span : _musicNode!.Span;
            clip.Sections.Add(new SectionIr(name, cursor, cursor + length, span.Start, span.Length, pickup, bar));
            bar += bars;
            starts.Add(cursor + pickup);
            cursor += length;
        }
        clip.TotalBeats = cursor + (cursor > 0 && _active.Count > 0 ? _active.Max(d => d.Delay) : 0);
        if (mapped)
        {
            (clip.Tempos, clip.Meters) = ([.. _tempos], [.. _meters]);
            (clip.Tempo, clip.BeatsPerBar, clip.BeatUnit) = (_tempos[0].Bpm, _meters[0].BeatsPerBar, _meters[0].BeatUnit);
        }

        foreach (var dancer in _active)
        {
            var ir = new DancerIr
            {
                Id = dancer.Id, Name = dancer.Name == "" ? dancer.Id : dancer.Name, Figure = dancer.Figure,
                X = dancer.X, Z = dancer.Z, FacingDeg = dancer.FacingDeg, Free = dancer.Free, Model = dancer.Model,
                ModelHeight = dancer.Model is null ? null : dancer.ModelHeight,
                Sings = Sung(dancer),
                Mic = dancer.Mic,
                Juggles = dancer.Juggles,
            };
            var sink = new Dictionary<string, List<Raw>>();
            int trackIndex = 0;
            double before = double.NegativeInfinity;   // where the last word the dancer has danced so far begins
            for (int i = 0; i < plays.Count; i++)
            {
                if (!_sections.TryGetValue(plays[i].Name, out var section) || dancer.In is not null && !dancer.In.Contains(plays[i].Name))
                {
                    // A section stood through is stood through: what comes after it sets out in its last bar.
                    before = Math.Max(before, LastBar(clip.Sections[i]) + dancer.Delay);
                    continue;
                }
                Place(plays[i].Beats is null && !mapped ? null : starts[i], starts[i] + dancer.Delay);
                _playing = plays[i].Name;
                _verse = plays.Take(i).Count(p => p.Name == plays[i].Name) + 1;
                double upbeat = UpbeatOf(plays[i].Name, Bars.MeterAt(_meters, starts[i]).BeatsPerBar);
                double last = before;
                foreach (var track in TracksOf(section, dancer.Figure))
                    last = Math.Max(last, BindTrack(track, dancer, clip, sink, starts[i] + dancer.Delay, trackIndex++, i, upbeat, before));
                // No earlier than the last bar either: a section whose rows end early is stood through to there.
                before = Math.Max(last, LastBar(clip.Sections[i]) + dancer.Delay);
            }
            Place(null);
            CheckTurnsAtOnce(sink);
            // The quality row (DESIGN.md 130): a word that does not say how its part goes to it is given what the row
            // says at its beat — the last word of the row at or before it. The feet land where they go: not theirs.
            var qualities = sink.TryGetValue(Channels.Quality, out var given) ? given.OrderBy(r => r.Seg.T0).ThenBy(r => r.Order).Select(r => r.Seg).ToList() : null;
            foreach (string channel in Channels.All)
            {
                if (!sink.TryGetValue(channel, out var raws))
                    continue;
                if (qualities is not null && channel != Channels.Support)
                {
                    foreach (var raw in raws)
                    {
                        if (raw.Seg.Given && raw.Seg.Kind is not (SegKinds.Hold or SegKinds.Stay or SegKinds.Release) && qualities.LastOrDefault(q => q.T0 <= raw.Seg.T0 + Epsilon) is { } says)
                            raw.Seg.Ease = says.Ease;
                    }
                }
                // A hand no word shapes has no row: a `then` of the whole body holds nothing of it (and the clip has no fingers).
                if (channel is Channels.LeftHand or Channels.RightHand or Channels.Face && raws.All(r => r.Seg.Kind == SegKinds.Hold))
                    continue;
                ir.Tracks[channel] = Resolve(channel, raws, clip, dancer.Delay);
            }
            // The juggle row: one pattern at a time, a later one cutting the one before short (DESIGN.md 118).
            if (sink.TryGetValue(Channels.Juggle, out var thrown))
            {
                var segs = thrown.OrderBy(r => r.Seg.T0).ThenBy(r => r.Order).Select(r => r.Seg).ToList();
                for (int k = 0; k + 1 < segs.Count; k++)
                    segs[k].T1 = segs[k].Until = Math.Min(segs[k].T1, segs[k + 1].T0);
                ir.Tracks[Channels.Juggle] = segs.Where(s => s.T1 > s.T0 + Epsilon).ToList();
                if (dancer.Juggles is null && segs.Count > 0)
                    Error("SH1043", new TextSpan(segs[0].Src, segs[0].Len), $"{dancer.Id} has nothing to throw: say what on its dancer line, dancer {dancer.Id} humanoid juggles balls (or clubs, or rings).");
            }
            CheckThrough(ir, clip);
            // A mark names an arrival: one whose event lost its part to another track at that moment names nothing.
            clip.Marks.AddRange(_marks.Where(m => m.Raws.Count == 0 || m.Raws.Any(r => Arrives(r.Raw, m.Mark.Beat, sink[r.Channel]))).Select(m => m.Mark));
            _marks.Clear();
            CheckOppositeTargets(ir, clip.Loop);
            clip.Dancers.Add(ir);
        }
        clip.Marks.Sort((a, b) => a.Beat.CompareTo(b.Beat));
    }

    /// <summary>Where the last bar of a play of a section begins.</summary>
    private double LastBar(SectionIr section) =>
        Math.Max(section.T0, section.T1 - Bars.MeterAt(_meters, Math.Max(section.T0, section.T1 - Epsilon)).BeatsPerBar);

    /// <param name="play">Which play of the score this is: a later one wins where two meet, which is how an upbeat takes the end of what is before it.</param>
    /// <param name="before">Where the last word of what the dancer danced before this section begins: this row's first word sets out no earlier.</param>
    /// <returns>Where the last word of the row begins.</returns>
    private double BindTrack(SyntaxNode track, DancerSpec dancer, MotionIr clip, Dictionary<string, List<Raw>> sink, double start, int index, int play, double upbeat, double before)
    {
        var name = track.Token(SyntaxKind.Identifier)!;
        var channels = ChannelsOf(name.Text)!;
        var ctx = new Ctx(dancer, clip, sink, dancer.Mirror ? channels.Select(Channels.Mirror).ToArray() : channels, name.Text,
            [play, Channels.All.Length - channels.Length, index], dancer.Delay, Mirror: dancer.Mirror, Free: dancer.Free, CheckBars: BarsKnown, Since: before);

        bool early = BeginsWithUpbeat(track, channels, name.Text, upbeat, start);
        double time = early ? start - upbeat : start, barStart = time;
        _upbeatEnd = early ? start : double.NaN;
        _every = double.NaN;   // each juggle row says its own
        double since = Walk(track, ctx, ref time, ref barStart);
        _upbeatEnd = double.NaN;

        double rest = time - barStart;
        var meter = MeterAt(ctx, barStart);
        if (BarsKnown && rest > Epsilon && Math.Abs(rest - meter.BeatsPerBar) > Epsilon && track.DescendantNodes().Any(n => n.Kind == SyntaxKind.BarLine))
        {
            Report("SH1002", DiagnosticSeverity.Warning, name.Span,
                $"The last bar of this track has {Format(rest)} beats; time {meter.BeatsPerBar}/{meter.BeatUnit} has {meter.BeatsPerBar}.");
        }
        return since;
    }

    // ---------------------------------------------------------------- rows of events

    /// <summary>
    /// A bar line closes exactly one bar (the caller has made a bar with nothing in it a whole,
    /// empty one). After a miscount the next bar is counted from here.
    /// </summary>
    private void CloseBar(SyntaxNode line, Ctx ctx, double time, ref double barStart)
    {
        double beats = (time - barStart) / ctx.Scale;
        if (_probing && ctx.Depth == 0 && double.IsNaN(_firstBar))
            _firstBar = beats;
        var meter = MeterAt(ctx, barStart);
        int perBar = meter.BeatsPerBar;
        // The bar a row's upbeat is in is as short as the upbeat.
        bool upbeat = ctx.Depth == 0 && barStart < _upbeatEnd - Epsilon && Math.Abs(time - _upbeatEnd) < Epsilon;
        if (ctx.CheckBars && !upbeat && beats > Epsilon && Math.Abs(beats - perBar) > Epsilon)
        {
            // Say where the tie goes: the first event that starts in the bar and ends after it.
            double barEnd = barStart + perBar * ctx.Scale;
            var across = _barEvents.FirstOrDefault(e => e.T0 < barEnd - Epsilon && e.T1 > barEnd + Epsilon);
            string hint = beats < perBar ? ""
                : across.Word is null ? " An event that runs across a bar line is tied over it, as in kick:1~ | :2"
                : TieHint(across.Word.ToString().Trim(), (barEnd - across.T0) / ctx.Scale, (across.T1 - barEnd) / ctx.Scale, MeterAt(ctx, barEnd).BeatsPerBar);
            string changed = meter == _meters[0] ? "" : $" (the {(_music is null ? "time changes" : "song changes time")} on the way: `shosa check` says where)";
            // A section that counts in another time than the file's says so itself: the one before it does not say it for it.
            var section = _sections.FirstOrDefault(s => s.Value.Span.Start <= line.Span.Start && line.Span.Start < s.Value.Span.End).Key;
            if (_music is null && section is not null && _heads.GetValueOrDefault(section) is { Time: null }
                && _heads.Values.FirstOrDefault(h => h.Time is { } other && Math.Abs(other.Beats - beats) < Epsilon) is { Time: { } meant })
                hint = $" Section '{section}' writes no time, so its bars are the file's {_beatsPerBar}/{_beatUnit}: if it is in {meant.Beats}/{meant.Unit}, begin it with `time {meant.Beats}/{meant.Unit}`.";
            Error("SH1002", line.Span, $"The bar that ends here has {Format(beats)} beats; time {meter.BeatsPerBar}/{meter.BeatUnit} has {perBar}{changed}.{hint}");
        }
        _barEvents.Clear();
        barStart = time;
    }

    /// <summary>
    /// How to write an event that runs over the end of its bar: <paramref name="first"/> beats of
    /// it are in the bar, <paramref name="rest"/> after. One that runs over several bar lines is
    /// tied over each of them — or its row is written without bar lines.
    /// </summary>
    private static string TieHint(string word, double first, double rest, int perBar)
    {
        if (rest <= perBar + Epsilon)
            return $" '{word}' runs across the bar line: tie it over, {word}:{Format(first)}~ | :{Format(rest)}";

        int whole = (int)Math.Floor(rest / perBar + Epsilon);
        double last = rest - whole * perBar;
        if (last <= Epsilon)
        {
            whole--;
            last = perBar;
        }
        string middle = whole <= 2
            ? string.Concat(Enumerable.Repeat($":{perBar}~ | ", whole))
            : $"… {whole} bars of :{perBar}~ | … ";
        return $" '{word}' runs across {whole + 1} bar lines: tie it over each, {word}:{Format(first)}~ | {middle}:{Format(last)} — or leave the bar lines out of this row";
    }

    /// <summary>The events since the last bar line, for the hint of SH1002.</summary>
    private readonly List<(SyntaxNode? Word, double T0, double T1)> _barEvents = [];   // (the target as it is in the tree: its text is made only for a hint)

    /// <summary>Which plays of its section a `verse` is for: 2, 1,3 or 1-2 (the lexer reads -2 as one number).</summary>
    private static HashSet<int> VerseNumbers(SyntaxNode verse)
    {
        var plays = new HashSet<int>();
        int before = 0;
        foreach (var token in Tokens(verse, SyntaxKind.Number))
        {
            int n = (int)Math.Clamp(Number(token), -999, 999);
            for (int k = n < 0 ? before + 1 : n; k <= Math.Abs(n); k++)
                plays.Add(k);
            before = Math.Abs(n);
        }
        return plays;
    }

    /// <summary>
    /// Verses written next to each other share one place in the row: on a play of the section
    /// the ones that name it are done, and the place is as long as the longest of them all, so
    /// that what follows starts at the same beat every time.
    /// </summary>
    private (double Time, double BarStart) Verses(List<SyntaxNode> run, Ctx ctx, double start, double barStart,
        List<(double T0, double T1, Func<double, Ctx, double> Play)> before, double rowStart)
    {
        if (ctx.Depth > 0)
            Error("SH1034", run[0].Token(SyntaxKind.Identifier)!.Span, "A `verse` is written in a section's track: it is the section that is played a first and a second time, not a move.");
        double end = start, bars = barStart;
        foreach (var verse in run)
        {
            var numbers = VerseNumbers(verse);
            if (numbers.Contains(0))
                Error("SH1034", verse.Token(SyntaxKind.Number)!.Span, "Plays are counted from 1: verse 1 is the first time the section is played.");
            if (verse.Child(SyntaxKind.Sequence) is not { } rows)
                continue;
            double t = start, b = barStart;
            // The others are walked too, for their length and for what is wrong in them, and write nothing.
            Walk(rows, numbers.Contains(_verse) ? ctx : ctx with { Clip = null, Sink = [] }, ref t, ref b, [.. before], rowStart);
            if (t > end + Epsilon)
                (end, bars) = (t, b);
        }
        return (end, bars);
    }

    /// <returns>Where the last word of the row begins (what the row was given, if it has none): the word after it sets out no earlier.</returns>
    private double Walk(SyntaxNode parent, Ctx ctx, ref double time, ref double barStart,
        List<(double T0, double T1, Func<double, Ctx, double> Play)>? before = null, double? beganAt = null)
    {
        var items = parent.ChildNodes();
        // What this row has done so far, so that `%` can do a bar of it again: kept only in a row that has a `%` or a
        // `verse` (whose rows are given what was done before them), the only ones that read it.
        List<(double T0, double T1, Func<double, Ctx, double> Play)>? done = before;
        for (int i = 0; done is null && i < items.Count; i++)
        {
            if (items[i].Kind is SyntaxKind.BarRepeat or SyntaxKind.Verse)
                done = [];
        }
        double rowStart = beganAt ?? time, written = 0;   // written: the length of the last bar a line closed in this row
        double since = ctx.Since;                         // where the word before the next one begins
        var given = ctx;

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!ctx.Since.Equals(since))
                ctx = given with { Since = since };
            switch (item.Kind)
            {
                case SyntaxKind.BarLine:
                    if (time - barStart > Epsilon)
                    {
                        written = time - barStart;
                    }
                    else
                    {
                        // A bar with nothing in it is a bar in which this row says nothing (as in Lily#):
                        // `| |`, the line a row begins with.
                        double empty = !BarsKnown && written > 0 ? written : MeterAt(ctx, time).BeatsPerBar * ctx.Scale;
                        done?.Add((time, time + empty, (start, c) => start + MeterAt(c, start).BeatsPerBar * c.Scale));
                        since = time;
                        time += empty;
                    }
                    CloseBar(item, ctx, time, ref barStart);
                    break;

                case SyntaxKind.BarRepeat:
                {
                    // % is the bar before it again, %N the N bars before it; it stands alone in its bar.
                    // The bars done again are as long as the bar the sign stands in.
                    int bars = item.Token(SyntaxKind.Number) is { } n ? (int)Math.Clamp(Number(n), 1, 999) : 1;
                    // Where the song could not be read its time is not known: a bar is then as long as the one written before.
                    double bar = !BarsKnown && written > 0 ? written : MeterAt(ctx, time).BeatsPerBar * ctx.Scale;
                    double span = bars * bar, from = time - span;
                    done ??= [];   // never null here: the row has a `%`, so the loop above made it
                    var again = done.Where(e => e.T1 > from + Epsilon && e.T1 - e.T0 > Epsilon).ToList();
                    if (Math.Abs(time - barStart) > Epsilon)
                        Error("SH1027", item.Span, "'%' stands alone between bar lines: a b | % | % |");
                    else if (from < rowStart - Epsilon || again.Count == 0)
                        Error("SH1027", item.Span, bars == 1 ? "There is no bar before this '%' to do again." : $"There are not {bars} bars before this '%{bars}' to do again.");
                    else if (again[0].T0 < from - Epsilon)
                        Error("SH1027", item.Span, "An event is tied into the bar this '%' would do again, so that bar is not a whole. Write the bar out.");
                    else
                    {
                        var replay = ctx with { Src = ctx.Src ?? item.Span, CheckBars = false };
                        // The first of them comes after the word before the sign, not after what was before it
                        // where it was written (the section before, at a row's first bar).
                        for (int k = 0; k < again.Count; k++)
                        {
                            var entry = again[k];
                            done.Add((entry.T0 + span, entry.Play(entry.T0 + span, k == 0 ? replay with { Since = since, After = true } : replay), entry.Play));
                            since = entry.T0 + span;
                        }
                    }
                    time += span;
                    barStart = time - bar;   // the line after it closes one bar, as after any other
                    break;
                }

                case SyntaxKind.Verse:
                {
                    int lastVerse = i;
                    while (lastVerse + 1 < items.Count && items[lastVerse + 1].Kind == SyntaxKind.Verse)
                        lastVerse++;
                    var run = new List<SyntaxNode>(lastVerse - i + 1);
                    for (int k = i; k <= lastVerse; k++)
                        run.Add(items[k]);
                    done ??= [];   // never null here: the row has a `verse`, so the loop above made it
                    var soFar = done.ToList();
                    double t0 = time, row0 = rowStart, lag = t0 - since;
                    (time, barStart) = Verses(run, ctx, t0, barStart, soFar, rowStart);
                    // Done again by a `%`, it is the verse of the play then, with the bars before it moved along.
                    done.Add((t0, time, (start, c) =>
                        Verses(run, Again(c, start - lag), start, start, [.. soFar.Select(e => (e.T0 + start - t0, e.T1 + start - t0, e.Play))], row0 + start - t0).Time));
                    since = t0;
                    i = lastVerse;
                    break;
                }

                case SyntaxKind.Every:
                {
                    // A throw every so many beats, from here on in the row (DESIGN.md 118). Takes no time.
                    var numbers = Tokens(item, SyntaxKind.Number);
                    double every = numbers.Count switch
                    {
                        1 => Number(numbers[0]),
                        2 when Number(numbers[1]) != 0 => Number(numbers[0]) / Number(numbers[1]),
                        _ => double.NaN,
                    };
                    if (numbers.Count > 0 && !(every > 0))
                        Error("SH1042", item.Span, "every takes the beats from one throw to the next: every 1/2 throws on every quaver of 4/4, every 1 on every beat.");
                    _every = every > 0 ? every : 0.5;
                    break;
                }

                case SyntaxKind.Overlay:
                {
                    double t0 = time, lag = t0 - since;
                    since = Overlay(item, ctx, ref time, ref barStart);
                    done?.Add((t0, time, OverlayAgain(item, lag)));
                    break;
                }

                case SyntaxKind.Event:
                {
                    if (item.Child(SyntaxKind.Target) is null)
                    {
                        // A length alone: only the rest of a tied event, which the event before it has taken.
                        Error("SH1028", item.Span, "A length alone continues the event tied to it: kick:1~ | :2");
                        time += (item.Child(SyntaxKind.Duration) is { } alone ? WrittenLength(alone) ?? 1 : 1) * ctx.Scale;
                        break;
                    }

                    // kick:1~ | :2 is one event of three beats; the bar lines inside it are checked where they fall.
                    double extra = 0;
                    List<(SyntaxNode? Line, double Length)>? inside = null;
                    int last = i;
                    bool tied = item.Token(SyntaxKind.Tilde) is not null;
                    for (int j = i + 1; tied && j < items.Count; j++)
                    {
                        if (items[j].Kind == SyntaxKind.BarLine)
                        {
                            (inside ??= []).Add((items[j], 0));
                        }
                        else if (items[j].Kind == SyntaxKind.Event && items[j].Child(SyntaxKind.Target) is null)
                        {
                            double more = items[j].Child(SyntaxKind.Duration) is { } d ? WrittenLength(d) ?? 0 : 0;
                            (inside ??= []).Add((null, more));
                            extra += more;
                            last = j;
                            tied = items[j].Token(SyntaxKind.Tilde) is not null;
                        }
                        else
                        {
                            break;
                        }
                    }
                    if (tied)
                        Error("SH1028", (items[last].Token(SyntaxKind.Tilde) ?? item.Token(SyntaxKind.Tilde))!.Span, "'~' ties an event to the length written after it: kick:1~ | :2");

                    double t0 = time, bars0 = barStart;
                    _inner = double.NaN;
                    BindEvent(item, ctx, ref time, ref barStart, extra);
                    double innerSince = _inner;
                    _inner = double.NaN;
                    if (ctx.CheckBars && last == i)
                        _barEvents.Add((item.Child(SyntaxKind.Target)!, t0, time));
                    if (last > i)
                    {
                        // Walk the pieces again for their bar lines.
                        double t = time - extra * ctx.Scale;
                        barStart = bars0;
                        for (int j = i + 1; j <= last; j++)
                        {
                            var piece = inside![j - i - 1];   // last > i: a piece was added for each item up to it
                            if (piece.Line is not null)
                                CloseBar(piece.Line, ctx, t, ref barStart);
                            else
                                t += piece.Length * ctx.Scale;
                        }
                        i = last;
                    }
                    double lag = t0 - since;
                    done?.Add((t0, time, EventAgain(item, lag, extra)));
                    // After a move, the word before the next one is the move's last word, not all of the move.
                    since = double.IsNaN(innerSince) ? t0 : Math.Max(t0, innerSince);
                    break;
                }
            }
        }
        return since;
    }

    // An item of a row, for a `%` to do again at another beat. (Made here and not in Walk, where what they keep
    // would be made for every item of every row, whether a `%` follows or not.)
    private Func<double, Ctx, double> EventAgain(SyntaxNode item, double lag, double extra) =>
        (start, c) => { double t = start, b = start; BindEvent(item, Again(c, start - lag), ref t, ref b, extra); return t; };

    private Func<double, Ctx, double> OverlayAgain(SyntaxNode item, double lag) =>
        (start, c) => { double t = start, b = start; Overlay(item, Again(c, start - lag), ref t, ref b); return t; };

    /// <summary>
    /// What an item is bound in when a `%` does it again at another beat: the word before it begins as
    /// long before it as where it was written — but for the first item done again, which is told (After).
    /// </summary>
    private static Ctx Again(Ctx ctx, double since) => ctx.After ? ctx with { After = false } : ctx with { Since = since };

    /// <summary>
    /// Rows that start together. The whole is as long as its longest row; a later row wins.
    /// One row alone is a group: the unit `q` performs again.
    /// </summary>
    /// <returns>Where the last word of its rows begins, the earliest of them: the word after the group sets out no earlier.</returns>
    private double Overlay(SyntaxNode overlay, Ctx ctx, ref double time, ref double barStart)
    {
        double start = time, end = time, bars = barStart, since = double.PositiveInfinity;
        int row = 0, group = _groups++;
        foreach (var sequence in overlay.ChildNodes(SyntaxKind.Sequence))
        {
            double t = start, b = barStart;   // the rows share the track's bars
            since = Math.Min(since, Walk(sequence, ctx with { Priority = [.. ctx.Priority, row], Rows = [.. ctx.Rows ?? [], (group, row)] }, ref t, ref b));
            if (row++ == 0 || t > end + Epsilon)
                (end, bars) = (Math.Max(end, t), b);
        }
        time = end;
        barStart = bars;
        return double.IsPositiveInfinity(since) ? ctx.Since : since;
    }

    /// <summary>The group `q` stands for: the nearest one in braces written before it in the same track.</summary>
    private SyntaxNode? GroupBefore(SyntaxNode ev)
    {
        // (Found once for each `q`: it is asked every time its row is walked, and the answer is the tree's. DESIGN.md 120.14.)
        if (_groupBefore.TryGetValue(ev, out var known))
            return known;
        var track = ev.Parent;
        while (track is not null && !(track.Kind == SyntaxKind.Track))
            track = track.Parent;
        return _groupBefore[ev] = track?.DescendantNodes().Where(n => n.Kind == SyntaxKind.Overlay && n.Span.End <= ev.Span.Start).MaxBy(n => n.Span.End);
    }

    private readonly Dictionary<SyntaxNode, SyntaxNode?> _groupBefore = new(ReferenceEqualityComparer.Instance);

    /// <summary>`q`: the group before it again, stretched to the length written, mirrored if it says so.</summary>
    private void BindAgain(SyntaxNode ev, SyntaxToken word, Ctx ctx, ref double time, ref double barStart, double extra)
    {
        double? written = ev.Child(SyntaxKind.Duration) is { } duration ? WrittenLength(duration) : null;
        if (InBars(ev.Child(SyntaxKind.Duration)))
            Error("SH1033", ev.Child(SyntaxKind.Duration)!.Span, "Only `skip` and `then` are counted in bars: skip:3bar, then:2bar. 'q' takes beats: q:8");
        var group = GroupBefore(ev);
        if (group is null)
        {
            Error("SH1026", word.Span, "'q' does the group in braces before it again, and no group is written before this one in the track: { a b } q q");
            time += ((written ?? 1) + extra) * ctx.Scale;
            return;
        }

        double natural = 0, unused = 0;
        _mute++;
        Overlay(group, ctx with { Clip = null, Sink = [], Scale = 1, CheckBars = false, Depth = ctx.Depth + 1 }, ref natural, ref unused);
        _mute--;
        if (natural <= Epsilon)
            natural = 1;
        if (written is <= 0)
        {
            Error("SH1009", ev.Child(SyntaxKind.Duration)!.Span, "A group takes time: give it a length, or none (then it is as long as it was written).");
            written = null;
        }

        bool mirror = false, free = false;
        foreach (var annotation in ev.ChildNodes(SyntaxKind.Annotation))
        {
            if (annotation.Token(SyntaxKind.Identifier) is not { } name)
                continue;
            if (name.Text == "mirror")
                mirror = true;
            else if (name.Text == "free")
                free = true;
            else
                Error("SH1010", name.Span, $"'@{name.Text}' cannot be put on 'q': it takes @mirror and @free.");
        }

        double length = ((written ?? natural) + extra) * ctx.Scale;
        var src = ctx.Src ?? ev.Span;
        double t = time, b = barStart;
        Overlay(group, ctx with
        {
            Scale = length / natural, Mirror = ctx.Mirror ^ mirror, Free = ctx.Free || free, Src = src, Depth = ctx.Depth + 1,
            CheckBars = ctx.CheckBars && written is null && extra == 0,
        }, ref t, ref b);
        time += length;
        barStart = b;
        double began = time - length + Wrap(ctx, time - length);
        if (ev.Child(SyntaxKind.Mark)?.Token(SyntaxKind.Identifier) is { } mark && ctx.Clip is not null && began > -Epsilon)
            _marks.Add((new MarkIr(Math.Max(0, began), mark.Text, ctx.Dancer.Id, src.Start, src.Length, _playing, _verse), []));
    }


    /// <summary>The length a move has when it is written without one: its longest track.</summary>
    private double Natural(string name)
    {
        if (_natural.TryGetValue(name, out double known))
            return known;
        var definition = _defs[name];
        if (definition.Kind == SyntaxKind.PoseDecl || !_expanding.Add(name))
            return 1;
        double length = 0;
        _mute++;
        foreach (var track in definition.ChildNodes(SyntaxKind.Track))
        {
            if (track.Token(SyntaxKind.Identifier) is not { } trackName || ChannelsOf(trackName.Text) is not { } channels)
                continue;
            double time = 0, bar = 0;
            Walk(track, new Ctx(Nobody, null, [], channels, trackName.Text, [0], double.NaN, Free: true, Depth: 1), ref time, ref bar);
            length = Math.Max(length, time);
        }
        _mute--;
        _expanding.Remove(name);
        return _natural[name] = length > Epsilon ? length : 1;
    }

    /// <summary>`:3bar`: a length counted in bars, which only a `skip` or a `then` at the start of a bar has.</summary>
    private static bool InBars(SyntaxNode? duration) =>
        duration?.Token(SyntaxKind.Identifier)?.Text == "bar";

    /// <summary>The beats of so many bars from a place: each bar is as long as the time it is in.</summary>
    private double BarsFrom(double bars, Ctx? ctx, double time, out double lastBar)
    {
        lastBar = _meters.Count > 0 ? _meters[0].BeatsPerBar : _beatsPerBar;
        if (ctx is null)
            return bars * lastBar;
        double beats = 0;
        for (double left = bars; left > Epsilon; left -= 1)
        {
            lastBar = MeterAt(ctx, time + beats * ctx.Scale).BeatsPerBar;
            beats += Math.Min(1, left) * lastBar;
        }
        return beats;
    }

    private double? WrittenLength(SyntaxNode duration, Ctx? ctx = null, double time = 0)
    {
        if (duration.Token(SyntaxKind.Number) is not { } number)
            return null;
        double value = Number(number);
        if (duration.Token(SyntaxKind.Number, 1) is { } under)
            value = Number(under) != 0 ? value / Number(under) : -1;
        if (value < 0)
        {
            Error("SH1009", duration.Span, "A length is a number of beats, seconds or frames: :2, :1/2, :0.3s, :12f.");
            return 1;
        }
        // Seconds and frames become beats here, so bars are still checked.
        return duration.Token(SyntaxKind.Identifier)?.Text switch
        {
            "s" => value * _unitTempo / 60,
            "f" => value / _fps * _unitTempo / 60,
            "bar" => BarsFrom(Math.Min(value, 9999), ctx, time, out _),
            _ => value,
        };
    }

    private void BindEvent(SyntaxNode ev, Ctx ctx, ref double time, ref double barStart, double extra = 0)
    {
        var target = ev.Child(SyntaxKind.Target);
        // The words of the target, and whether one of them has a bracket after it. (By hand, and the parts only once
        // they are wanted: this is asked of every word of every row, every time it is walked. DESIGN.md 120.14.)
        var words = new List<SyntaxToken>();
        bool bracketed = false, missing = false;
        if (target is not null)
        {
            var inTarget = target.Children();
            for (int i = 0, before = 0; i < inTarget.Count; i++)
            {
                if (inTarget[i] is SyntaxToken token)
                {
                    missing |= token.IsMissing;
                    if (token.Kind is SyntaxKind.Identifier or SyntaxKind.Number && !token.IsMissing)
                    {
                        words.Add(token);
                        before++;
                    }
                }
                else if (inTarget[i] is SyntaxNode { Kind: SyntaxKind.Arguments } && before > 0)
                    bracketed = true;
            }
        }
        bool juggle = ctx.TrackName == Channels.Juggle;
        bool quality = ctx.TrackName == Channels.Quality;
        SyntaxNode? definition = words.Count == 1 && !bracketed && !juggle && !quality ? _defs.GetValueOrDefault(words[0].Text) : null;
        // In a hand's row a hand's own word is meant (`point`, `open`), whatever a file has named so: they are not reserved (DESIGN.md 126).
        if (definition is not null && IsHandRow(ctx.Channels) && Vocabulary.Has(Vocabulary.HandShapes, words[0].Text))
            definition = null;
        // And in the face's row the face's (`smile`, `closed`): DESIGN.md 131.
        if (definition is not null && ctx.Channels is [Channels.Face] && (Vocabulary.Has(Vocabulary.FaceLooks, words[0].Text) || Vocabulary.Has(Vocabulary.FaceEyes, words[0].Text)))
            definition = null;
        if (words.Count == 1 && !bracketed && words[0].Text == Vocabulary.Again && ctx.ForcedLength is null)
        {
            BindAgain(ev, words[0], ctx, ref time, ref barStart, extra);
            return;
        }

        double? written = ctx.ForcedLength is null && ev.Child(SyntaxKind.Duration) is { } duration ? WrittenLength(duration, ctx, time) : null;
        double? lastBar = null;   // of a length in bars: how long the last of them is
        if (ctx.ForcedLength is null && ev.Child(SyntaxKind.Duration) is { } inBars && InBars(inBars))
        {
            double count = Number(Tokens(inBars, SyntaxKind.Number)[0]);
            bool rest = words.Count == 1 && !bracketed && words[0].Text is Vocabulary.Skip or Vocabulary.Hold;
            if (!rest)
                Error("SH1033", inBars.Span, "Only `skip` and `then` are counted in bars: skip:3bar, then:2bar. A movement that runs across a bar line is tied over it: kick:1~ | :2");
            else if (Tokens(inBars, SyntaxKind.Number).Count > 1 || count < 1 || Math.Abs(count - Math.Round(count)) > Epsilon)
                Error("SH1033", inBars.Span, "Bars are counted whole: skip:1bar, skip:3bar. A part of a bar is written in beats.");
            else if (Math.Abs(time - barStart) > Epsilon)
                Error("SH1033", inBars.Span, "A length in bars starts at the start of a bar: fill this bar in beats first, then `| skip:3bar |`.");
            BarsFrom(Math.Max(1, Math.Round(count)), ctx, time, out double bar);
            lastBar = bar * ctx.Scale;
        }
        // A word is written at the beat the body is there, and its length is how long it stays: nothing has none.
        if (written == 0)
        {
            Error("SH1009", ev.Child(SyntaxKind.Duration)!.Span, words.Count > 0 && words[0].Text is "skip" or "then"
                ? $"A '{words[0].Text}' of no length does nothing: take it out, or give it a length."
                : "A word takes time: its length is how long the body stays there. The first word of a score is the pose it starts in, with no ':0': guard jab");
            written = 1;
        }
        // A juggle word with no length is its throws as written, one throwing beat each (DESIGN.md 118.47): `3 3 531 4 3`.
        double? thrown = juggle && written is null && ctx.ForcedLength is null ? Literal(target, words) : null;
        double length = ctx.ForcedLength ?? ((written ?? thrown ?? (definition is not null ? Natural(words[0].Text) : 1)) + extra) * ctx.Scale;
        double t0 = time, t1 = time + length;
        time = t1;
        if (lastBar is { } closing)
            barStart = t1 - closing;   // the line after it closes one bar, as after `%3`

        if (target is null || words.Count == 0 || missing)
            return;   // the parser has already said what is missing

        // Walked only for how long it is (a section's length, a move's, a group's, where a first bar ends), the word
        // has said all it has to say: nothing below is kept, and nothing below is said (DESIGN.md 120.14).
        // A move is still asked its own length here, as it is where it is laid out: asked first in another place, a move
        // that uses itself by way of another would be given another length.
        if (_mute > 0)
        {
            if (definition is { Kind: SyntaxKind.MoveDecl } && !_expanding.Contains(words[0].Text))
                Natural(words[0].Text);
            return;
        }

        // The parts of a word in one order, so that the same word is always written the same way:
        // the target, its length, how it gets there, its mark. kick:2@mirror!hit
        int rank = 0;
        var said = ev.ChildNodes();
        for (int i = 0; i < said.Count; i++)
        {
            var part = said[i];
            int own = part.Kind switch { SyntaxKind.Duration => 1, SyntaxKind.Annotation => 2, SyntaxKind.Mark => 3, _ => 0 };
            if (own == 0)
                continue;
            if (own < rank)
            {
                Error("SH1040", part.Span, "A word is written in this order: the target, its length, then @ and the mark: kick:2@mirror!hit, fwd.up(25):1@sharp!hit.");
                break;
            }
            rank = own;
        }
        // The tie is the length's own: it says the length goes on. kick:1~@sharp | :2
        if (ev.Token(SyntaxKind.Tilde) is { } tie)
        {
            var parts = ev.Children();
            int at = 0;
            while (at < parts.Count && !(parts[at] is SyntaxToken { Kind: SyntaxKind.Tilde }))
                at++;
            if (at == 0 || parts[at - 1] is not SyntaxNode { Kind: SyntaxKind.Duration })
            {
                // The word as it is written right: the tie moved to its length.
                static string Text(object part) => part is SyntaxToken token ? token.Text : string.Concat(((SyntaxNode)part).DescendantTokens().Select(t => t.Text));
                var right = new System.Text.StringBuilder();
                bool timed = ev.Child(SyntaxKind.Duration) is not null;
                for (int i = 0; i < parts.Count; i++)
                {
                    if (i == at)
                        continue;
                    right.Append(Text(parts[i]));
                    if (timed ? parts[i] is SyntaxNode { Kind: SyntaxKind.Duration } : parts[i] is SyntaxNode { Kind: SyntaxKind.Target })
                        right.Append(timed ? "~" : ":1~");
                }
                Error("SH1040", tie.Span, timed
                    ? $"'~' is written straight after the length it ties, before any @ and mark: {right} | :2"
                    : $"'~' ties a length to the length written after it, so the word has its own length first: {right} | :2");
            }
        }

        if (quality)
        {
            // How the parts go to their words from this beat on (DESIGN.md 130): one of the marks' names; `then` and `skip` say nothing new.
            bool known = words.Count == 1 && !bracketed && Array.IndexOf(Vocabulary.Qualities, words[0].Text) >= 0;
            if (!known && !(words.Count == 1 && !bracketed && words[0].Text is Vocabulary.Hold or Vocabulary.Skip))
                Error("SH1044", target.Span, $"The quality row says how the parts go to their words, with the names of the marks: {string.Join(", ", Vocabulary.Qualities)} (quality {{ through:8 | sharp:4 smooth:4 | }}).{(words.Count > 0 ? Hint(words[0].Text, Vocabulary.Qualities) : "")}");
            else if (ev.Child(SyntaxKind.Annotation) is { } marked)
                Error("SH1044", marked.Span, "A word of the quality row is itself what `@` would say: it takes none.");
            else if (known && ctx.Clip is not null && t1 > Epsilon)
            {
                if (!ctx.Sink.TryGetValue(Channels.Quality, out var rowSays))
                    ctx.Sink[Channels.Quality] = rowSays = [];
                var span = ctx.Src ?? ev.Span;
                rowSays.Add(new Raw(new Seg { T0 = Math.Max(0, t0), T1 = t1, Ease = words[0].Text, Src = span.Start, Len = span.Length }, ctx.Priority, _order++, t0, ctx.Since));
            }
            return;
        }
        if (juggle)
        {
            BindJuggle(ev, target, words, ctx, t0, t1);
            return;
        }

        var annotations = NoAnnotations;   // (most words have none)
        for (int i = 0; i < said.Count; i++)
        {
            var annotation = said[i];
            if (annotation.Kind != SyntaxKind.Annotation || annotation.Token(SyntaxKind.Identifier) is not { } name)
                continue;
            if (Vocabulary.Has(Vocabulary.Annotations, name.Text))
                (annotations = annotations.Count == 0 ? [] : annotations).Add(annotation);
            else if (Vocabulary.Has(Vocabulary.Shapes, name.Text))
                // The shape a part arrives in is the target's own: `@` is only how it gets there.
                Error("SH1010", name.Span, $"'{name.Text}' is a word of the target, after the direction: {ShapeExample(name.Text)}. '@' says how a part gets to its word (@sharp, @linear), not the shape it arrives in.");
            else
                Error("SH1010", name.Span, $"There is no '@{name.Text}'.{Hint(name.Text, Vocabulary.Annotations.Select(w => w.Name))}");
        }
        bool Has(string name)
        {
            for (int i = 0; i < annotations.Count; i++)
            {
                if (annotations[i].Token(SyntaxKind.Identifier)!.Text == name)
                    return true;
            }
            return false;
        }
        if (!ctx.Channels.Contains(Channels.Support))
        {
            foreach (var annotation in annotations)
            {
                var name = annotation.Token(SyntaxKind.Identifier)!;
                if (name.Text is "small" or "large" or "turn")
                    Error("SH1010", name.Span, $"'@{name.Text}' is for a step.");
            }
        }
        else if (ctx.Channels.Length == 1)
        {
            // A foot is put down where it goes: it does not pass a place on the floor on its way (DESIGN.md 86.4).
            foreach (var annotation in annotations)
                if (annotation.Token(SyntaxKind.Identifier)!.Text == "through")
                    Error("SH1010", annotation.Token(SyntaxKind.Identifier)!.Span, "'@through' is for the shape of a part (an arm, a leg, the torso, the head, the height), not a step: a foot lands where it goes.");
        }

        bool mirror = ctx.Mirror ^ Has("mirror"), free = ctx.Free || Has("free");
        string? ease = ctx.EaseOverride;
        for (int i = annotations.Count - 1; ease is null && i >= 0; i--)
        {
            string how = annotations[i].Token(SyntaxKind.Identifier)!.Text;
            if (how is "smooth" or "sharp" or "linear" or "through")
                ease = how;   // the last one written
        }
        var src = ctx.Src ?? ev.Span;
        var mark = ev.Child(SyntaxKind.Mark)?.Token(SyntaxKind.Identifier);

        // This track says nothing: a wider one may. A leg's row gives the leg back to `steps`, the row that
        // has the foot otherwise: a leg held up is let go, and its foot goes where the steps have it, carried by
        // a step in that time if there is one (DESIGN.md 83.4). It loses to any other row that has the leg.
        bool release = words.Count == 1 && words[0].Text == Vocabulary.Skip
            && ctx.Channels.Length > 0 && ctx.Channels.All(c => c is Channels.LeftLeg or Channels.RightLeg);
        if (words.Count == 1 && words[0].Text == Vocabulary.Skip && !release)
            return;

        double wrap = Wrap(ctx, t0);
        if (definition is not null)
        {
            ExpandDefinition(definition, words[0], annotations, ctx with { Mirror = mirror, Free = free, Src = src }, t0, length, ease, scored: ctx.Src is null);
            if (mark is not null && ctx.Clip is not null && t0 + wrap > -Epsilon)
                _marks.Add((new MarkIr(Math.Max(0, t0 + wrap), mark.Text, ctx.Dancer.Id, src.Start, src.Length, _playing, _verse), []));
            return;
        }

        bool isHold = words.Count == 1 && words[0].Text == Vocabulary.Hold;
        if (ctx.Channels.Length > 2 && !isHold)
        {
            Error("SH1019", words[0].Span, _defs.Count == 0 && Vocabulary.Reserved.Contains(words[0].Text)
                ? $"'body' takes poses and moves you have defined, `then` and `skip`. '{words[0].Text}' belongs in the track of its part: arms, steps, torso ..."
                : $"No pose or move is named '{words[0].Text}'.{Hint(words[0].Text, _defs.Keys)}");
            return;
        }

        // Where the feet stand (steps), and how high the body stands on them (height): two rows.
        Seg? feet = null, height = null;
        if (!isHold && ctx.Channels.Contains(Channels.Support))
            feet = Meant(ev, Channels.Support, target, annotations, mirror, free, ctx);
        if (!isHold && ctx.Channels.Contains(Channels.Height))
            height = Meant(ev, Channels.Height, target, annotations, mirror, free, ctx);

        // The word's own time, in the clip. What is before beat 0 (an upbeat the score starts with) is
        // over the end of a loop, where it takes the part from the last play as it would from the one
        // before it; in any other score it is before anything is seen, and is not there.
        (double T0, double T1, bool Wrapped) first = default, second = default;   // (two at most: no list for them)
        int pieces = 0;
        if (ctx.Clip is null)
            (first, pieces) = ((t0, t1, false), 1);
        else if (wrap > 0)
        {
            (first, pieces) = ((t0 + wrap, Math.Min(t1, 0) + wrap, true), 1);
            if (t1 > Epsilon)
                (second, pieces) = ((0, t1, false), 2);
        }
        else if (t1 > Epsilon)
            (first, pieces) = ((Math.Max(0, t0), t1, false), 1);

        // What a mark of this word names: kept only for a word that has one.
        List<(string Channel, Raw Raw)>? raws = mark is not null && ctx.Clip is not null && t0 + wrap > -Epsilon ? [] : null;
        foreach (string channel in ctx.Channels)
        {
            var seg = release ? new Seg { Kind = SegKinds.Release }
                : isHold ? new Seg { Kind = SegKinds.Hold }
                : channel == Channels.Support ? feet
                : channel == Channels.Height ? height
                : Meant(ev, channel, target, annotations, mirror, free, ctx);
            if (seg is null)
                continue;
            seg.Src = src.Start;
            seg.Len = src.Length;
            if (ctx.Within is not null)
                (seg.Word, seg.WordLen, seg.Within) = (ev.Span.Start, ev.Span.Length, ctx.Within);
            seg.Free = free;
            seg.Ease = ease ?? "smooth";
            seg.Given = ease is null;

            if (!ctx.Sink.TryGetValue(channel, out var list))
                ctx.Sink[channel] = list = [];
            int order = _order++;
            for (int i = 0; i < pieces; i++)
            {
                var at = i == 0 ? first : second;
                // (The word's own segment for its last piece: it is this channel's alone, and nothing reads it after.)
                var piece = i == pieces - 1 ? seg : seg.Clone();
                (piece.T0, piece.T1) = (at.T0, at.T1);
                double moved = at.Wrapped ? wrap : 0;
                int[] priority = release ? [int.MinValue] : at.Wrapped ? [int.MaxValue, .. ctx.Priority.Skip(1)] : ctx.Priority;
                list.Add(new Raw(piece, priority, order, t0 + moved, ctx.Since + moved, ctx.Stance, ctx.Rows));
                if (i == 0)
                    raws?.Add((channel, list[^1]));
            }
        }
        // The moment a mark names is the beat its word is written at: the hand is there, the foot lands, the jump comes down.
        if (raws is not null)
            _marks.Add((new MarkIr(Math.Max(0, t0 + wrap), mark!.Text, ctx.Dancer.Id, src.Start, src.Length, _playing, _verse), raws));
    }

    /// <summary>
    /// What a word means on a channel: where the part goes, and how. It is the word's own — the same wherever its row is
    /// played, whatever the beat, for the same body and the same way round — so it is found once in a run and a copy of it
    /// given each time after (a section played three times by two dancers asked six times; DESIGN.md 120.14). What is
    /// wrong with the word is said the first time, which is the only time it was ever kept (<see cref="Report"/>).
    /// </summary>
    private Seg? Meant(SyntaxNode ev, string channel, SyntaxNode target, List<SyntaxNode> annotations, bool mirror, bool free, Ctx ctx)
    {
        var key = (ev, channel, mirror, free, ctx.Stance, ctx.Dancer);
        if (!_meant.TryGetValue(key, out var seg))
        {
            var parts = Parts(target);
            _meant[key] = seg = channel == Channels.Support ? BindSupport(parts, annotations, mirror, free, ctx)
                : channel == Channels.Height ? BindHeight(parts)
                : channel is Channels.Shoulders or Channels.Hips ? BindTurned(channel, parts, mirror)
                : channel == Channels.Turnout ? BindTurnout(parts)
                : channel is Channels.LeftHand or Channels.RightHand ? BindHand(channel, parts, mirror)
                : channel == Channels.Face ? BindFace(parts, annotations, mirror)
                : BindGesture(channel, parts, annotations, mirror, ctx);
        }
        return seg?.Clone();
    }

    private readonly Dictionary<(SyntaxNode Event, string Channel, bool Mirror, bool Free, bool Stance, DancerSpec Dancer), Seg?> _meant = [];

    private double _every = double.NaN;   // the juggle row's beats from one throw to the next, as its `every` says

    /// <summary>
    /// A word of a juggle row (DESIGN.md 118): a pattern in siteswap, thrown from its beat for its length,
    /// a throw every `every` beats. Whether it can follow the word before is the solver's to say: it is
    /// the balls in the air that decide, and they are counted in throws, not in words.
    /// </summary>
    /// <summary>
    /// How long a juggle word with no length is, in beats before the scale: its throws as written, each a throwing beat of the
    /// row's `every` (a pair two, as siteswap counts it; `*` twice the pairs). Null for `skip`, `then` and what is not siteswap
    /// (left to say what is wrong with it).
    /// </summary>
    private double? Literal(SyntaxNode? target, List<SyntaxToken> words)
    {
        if (target is null || words.Count == 0 || words is [{ Text: Vocabulary.Skip or Vocabulary.Hold }])
            return null;
        var (once, _) = Siteswap.Parse(target.ToString().Trim(), repeated: false);
        return once is null ? null : once.Beats.Count * (double.IsNaN(_every) ? 0.5 : _every);
    }

    private void BindJuggle(SyntaxNode ev, SyntaxNode target, List<SyntaxToken> words, Ctx ctx, double t0, double t1)
    {
        if (words is [{ Text: Vocabulary.Skip }])
            return;   // the hands hold what they have, and the arms dance their rows
        if (words is [{ Text: Vocabulary.Hold } hold])
        {
            Error("SH1041", hold.Span, "A juggle row does not hold a pattern still: `skip` stops throwing (the hands keep what they have and dance their rows); the next pattern starts again.");
            return;
        }
        string text = target.ToString().Trim();
        if (double.IsNaN(_every))
        {
            Error("SH1042", target.Span, "Say how often the hands throw before the first pattern of the row: juggle { every 1/2  3:8 } throws on every half beat.");
            _every = 0.5;
        }
        var (pattern, problem) = Siteswap.Parse(text);
        if (pattern is null)
        {
            // Thrown once through or less, it is a passage between two patterns (`3:3/2 4 51:2`): what is in the
            // air decides whether it can be thrown there, and the solver says so. Its spelling must still be siteswap.
            var (once, spelling) = Siteswap.Parse(text, repeated: false);
            if (once is null || Siteswap.Throws(t1 - t0, _every * ctx.Scale) > once.Beats.Count)
            {
                Error("SH1041", target.Span, $"'{text}' is not a pattern that can be juggled: {spelling ?? problem}.{(once is null ? "" : " Thrown once, as the way from one pattern to another, it can be: give it no more time than its throws.")}");
                return;
            }
            pattern = once;
        }
        else if (pattern.Balls == 0)
        {
            Error("SH1041", target.Span, $"'{text}' throws nothing. A pause in the throwing is `skip`.");
            return;
        }

        bool leftFirst = ctx.Mirror;
        var tricks = new List<string>();
        foreach (var annotation in ev.ChildNodes(SyntaxKind.Annotation))
        {
            if (annotation.Token(SyntaxKind.Identifier) is not { } name)
                continue;
            if (name.Text == "mirror")
                leftFirst = !leftFirst;
            else if (Vocabulary.Has(Vocabulary.Tricks, name.Text))
            {
                // Tricks (DESIGN.md 118.12): how the hands throw and catch, not what is thrown. Some cannot go together.
                string? clash = name.Text switch
                {
                    "penguinCatch" => tricks.FirstOrDefault(t => t is "clawCatch" or "backThrow" or "backCatch" or "underThrow" or "windmill" or "takeouts"),
                    "clawCatch" => tricks.FirstOrDefault(t => t is "penguinCatch" or "backCatch" or "takeouts"),
                    "backThrow" => tricks.FirstOrDefault(t => t is "underThrow" or "penguinCatch" or "windmill"),
                    "backCatch" => tricks.FirstOrDefault(t => t is "penguinCatch" or "clawCatch" or "mills" or "windmill" or "takeouts"),
                    "underThrow" => tricks.FirstOrDefault(t => t is "backThrow" or "penguinCatch" or "windmill"),
                    "mills" => tricks.FirstOrDefault(t => t is "windmill" or "backCatch"),
                    "windmill" => tricks.FirstOrDefault(t => t is "mills" or "penguinCatch" or "backThrow" or "backCatch" or "underThrow" or "tennis" or "halfShower" or "takeouts"),
                    // Whole patterns of their own: one at a time.
                    "tennis" => tricks.FirstOrDefault(t => t is "halfShower" or "takeouts" or "mills" or "windmill" or "reverse"),
                    "halfShower" => tricks.FirstOrDefault(t => t is "tennis" or "takeouts" or "mills" or "windmill" or "reverse"),
                    // Takeouts' hand catches from above in its own way: no other catch for it either.
                    "takeouts" => tricks.FirstOrDefault(t => t is "tennis" or "halfShower" or "mills" or "windmill" or "reverse" or "clawCatch" or "penguinCatch" or "backCatch"),
                    _ => null,
                };
                if (clash is not null)
                    Error("SH1010", name.Span, $"'@{name.Text}' and '@{clash}' cannot be thrown at once: a hand is in one place.");
                else if (!tricks.Contains(name.Text))
                    tricks.Add(name.Text);
            }
            else
                Error("SH1010", name.Span, $"'@{name.Text}' cannot be put on a pattern: it takes @mirror (the left hand throws first) and the tricks @{string.Join(", @", Vocabulary.Tricks.Select(w => w.Name))}.{Hint(name.Text, Vocabulary.Tricks.Select(w => w.Name))}");
        }
        if (ctx.Clip is null || t1 <= Epsilon)
            return;
        var src = ctx.Src ?? ev.Span;
        var seg = new Seg
        {
            Kind = SegKinds.Juggle, T0 = Math.Max(0, t0), T1 = t1, At = Math.Max(0, t0), Until = t1,
            Pattern = text, Every = _every * ctx.Scale, LeftFirst = leftFirst, Tricks = tricks.Count > 0 ? tricks : null, Src = src.Start, Len = src.Length,
        };
        if (!ctx.Sink.TryGetValue(Channels.Juggle, out var list))
            ctx.Sink[Channels.Juggle] = list = [];
        list.Add(new Raw(seg, ctx.Priority, _order++, t0, ctx.Since));
        if (ev.Child(SyntaxKind.Mark)?.Token(SyntaxKind.Identifier) is { } mark && t0 > -Epsilon)
            _marks.Add((new MarkIr(Math.Max(0, t0), mark.Text, ctx.Dancer.Id, src.Start, src.Length, _playing, _verse), []));
    }

    /// <summary>
    /// An upbeat of the first section is before the first beat of the score. In a loop it is over
    /// the end, which is what is played before the start: the beats to move such an event by.
    /// Otherwise there is nothing before it: what is all before beat 0 is not seen, and the score
    /// starts in whatever word has the part at beat 0.
    /// </summary>
    private static double Wrap(Ctx ctx, double t0) =>
        ctx.Clip is { Loop: true, TotalBeats: > 0 } clip && t0 < -Epsilon ? clip.TotalBeats : 0;

    /// <summary>
    /// A defined word in a track: the definition's tracks, each cut down to what the enclosing
    /// track covers, stretched to the length written here.
    /// </summary>
    private void ExpandDefinition(SyntaxNode definition, SyntaxToken name, List<SyntaxNode> annotations, Ctx ctx, double t0, double length, string? ease, bool scored = false)
    {
        bool isPose = definition.Kind == SyntaxKind.PoseDecl;
        foreach (var annotation in annotations)
        {
            var word = annotation.Token(SyntaxKind.Identifier)!;
            if (word.Text is "mirror" or "free" || (isPose && word.Text is "smooth" or "sharp" or "linear" or "through"))
                continue;
            Error("SH1010", word.Span, isPose
                ? $"'@{word.Text}' cannot be put on a pose: it takes @mirror, @free and @smooth, @sharp, @linear, @through."
                : $"'@{word.Text}' cannot be put on a move: it takes @mirror and @free.");
        }
        if (_expanding.Contains(name.Text))
        {
            Error("SH1017", name.Span, $"'{name.Text}' is used inside its own definition.");
            return;
        }

        double natural = isPose ? 1 : Natural(name.Text);
        // A move of Shosa's own styles squeezed to half its length or less plays every word of it twice as fast or more:
        // a bounce down on every beat shakes, down on every half beat (DESIGN.md 143). Said where the score writes it, not
        // inside a move, and not of moves the writer wrote (here or in a file of parts): whoever wrote `jab` knows how long
        // it is, and a quick jab is the point.
        if (!isPose && scored && Styles.Any(s => definition.Span.Start >= s.Start && definition.Span.Start < s.End) && natural > 0 && length <= natural / 2 + Epsilon)
            Report("SH1046", DiagnosticSeverity.Warning, name.Span, FormattableString.Invariant(
                $"'{name.Text}' is {natural:0.##} beats; written in {length:0.##} it is squeezed, every word of it {natural / length:0.#} times as fast. If that is not the point, give it its own length ('{name.Text}:{natural:0.##}'), or write the shorter thing in the row's own words."));
        double lastWord = double.PositiveInfinity;   // where the last word of its rows begins, the earliest of them
        _expanding.Add(name.Text);
        bool any = false;
        foreach (var track in definition.ChildNodes(SyntaxKind.Track))
        {
            if (track.Token(SyntaxKind.Identifier) is not { } trackName || ChannelsOf(trackName.Text) is not { } channels)
                continue;
            if (ctx.Mirror)
                channels = channels.Select(Channels.Mirror).ToArray();
            var shared = channels.Where(ctx.Channels.Contains).ToArray();
            if (shared.Length == 0)
                continue;
            any = true;

            var inner = ctx with
            {
                Channels = shared, Priority = [.. ctx.Priority, Channels.All.Length - channels.Length], Depth = ctx.Depth + 1,
                CheckBars = false, ForcedLength = null, EaseOverride = null, Stance = false,
                Within = $"{(isPose ? "pose" : "move")} {name.Text}",
            };
            double time = t0, bar = t0;
            if (!isPose)
                lastWord = Math.Min(lastWord, Walk(track, inner with { Scale = length / natural }, ref time, ref bar));
            else if (track.ChildNodes(SyntaxKind.Event).FirstOrDefault() is { } only)
                BindEvent(only, inner with { ForcedLength = length, EaseOverride = ease, Stance = true }, ref time, ref bar);
        }
        if (!any)
            Error("SH1015", name.Span, $"'{name.Text}' has nothing for the track '{ctx.TrackName}'.");
        _expanding.Remove(name.Text);
        _inner = double.IsInfinity(lastWord) ? double.NaN : lastWord;
    }

    // ---------------------------------------------------------------- who has each part, when

    private static int Compare(int[] a, int[] b)
    {
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y)
                return x.CompareTo(y);
        }
        return 0;
    }

    private static bool Beats(Raw a, Raw b) => Compare(a.Priority, b.Priority) is var c && (c > 0 || (c == 0 && a.Order > b.Order));

    /// <summary>
    /// SH2009. Two rows of an `&amp;` that both turn the shoulders at the same time. Any part two rows
    /// write goes to the later row, and for an arm that is what was meant: one move over another. The
    /// shoulders are the one part two moves that look apart — a punch of each arm — both need, so the
    /// turn of one is lost without a word of the source saying so. A pose's own turn is where
    /// the shoulders are kept, not something done: a move that comes back to it, or a row that only
    /// stands in it, loses nothing. The same for the hips.
    /// </summary>
    private void CheckTurnsAtOnce(Dictionary<string, List<Raw>> sink)
    {
        // A move used in a row has one place in the text for its `hips` and its `shoulders`: one warning says both.
        var shoulders = sink.TryGetValue(Channels.Shoulders, out var chest) ? TurnsLost(chest) : [];
        var hips = sink.TryGetValue(Channels.Hips, out var pelvis) ? TurnsLost(pelvis) : [];
        foreach (var span in shoulders.Union(hips))
        {
            var (both, goes) = (shoulders.Contains(span), hips.Contains(span)) switch
            {
                (true, true) => ("turn the hips and the shoulders", "they go"),
                (true, false) => ("turn the shoulders", "the shoulders go"),
                _ => ("turn the hips", "the hips go"),
            };
            Report("SH2009", DiagnosticSeverity.Warning, span,
                $"This row and a later row of the `&` both {both} at the same time, and {goes} with the later one: what is written here is not seen. Write it in one of the rows only, or put the two one after the other.");
        }
    }

    /// <summary>
    /// The turns that another row of their `&amp;` takes the part from. What is lost must be something done:
    /// a pose's word only keeps the part where it was. What takes it may be anything, a pose's word too —
    /// a move that begins by squaring itself (`loose:1 left@sharp …`) hides the whip of the row before it.
    /// </summary>
    private static List<TextSpan> TurnsLost(List<Raw> raws)
    {
        var spans = new List<TextSpan>();
        foreach (var lost in raws.Where(r => r is { Stance: false, Rows: not null }))
        {
            bool over = raws.Any(o => o.Rows is not null && o.Order != lost.Order && Beats(o, lost)
                && Math.Min(o.Seg.T1, lost.Seg.T1) - Math.Max(o.Seg.T0, lost.Seg.T0) > Epsilon
                && o.Rows.Any(a => lost.Rows!.Any(b => a.Group == b.Group && a.Row != b.Row)));
            var span = new TextSpan(lost.Seg.Src, lost.Seg.Len);
            if (over && !spans.Contains(span))
                spans.Add(span);
        }
        return spans;
    }

    /// <summary>Whether an event still has its part at the moment it arrives (the same rules as <see cref="Resolve"/>).</summary>
    private static bool Arrives(Raw raw, double beat, List<Raw> all)
    {
        double at = beat + 1e-4;   // just as its time begins
        return !all.Any(o => o.Order != raw.Order && o.Seg.T0 < at && at < o.Seg.T1 && Beats(o, raw));
    }

    /// <summary>
    /// One channel's words from every track that wrote it, to one row of segments.
    ///
    /// First, who has the part when: each word has it for its own time, and where two want it the
    /// narrower and the later wins. That makes the row a part would have if it were written alone:
    /// a run for each stretch one word has it. A word that gets the part back after a narrower
    /// one let go of it is a run of its own.
    ///
    /// Then each run is a segment: the part ARRIVES when the run begins, and makes its way there
    /// in the time of what is before it in the row (how much of it: <see cref="StepSeconds"/>).
    /// Where nothing had the part before it (a `skip`), that gap is what is before it. The first
    /// word of a score is the pose it starts in; in a loop the way to it is at the end.
    ///
    /// It never sets out before the word before it in its own row begins, so a part that nothing
    /// has written for a long time does not drift for all of that time.
    ///
    /// A step is taken or it is not: a word of the feet that only gets them back half-way through
    /// its time moves nothing. The height is a part of its own and moves and comes back like a gesture, so a
    /// row of `height` beside a pose or a walk takes the height and leaves the feet where they are.
    /// </summary>
    /// <summary>
    /// SH2017: a word passed through (`@through`) with no word going on from it at once: the part stops
    /// there all the same (the last word, a `then` after it), so the mark says nothing (DESIGN.md 86.4).
    /// </summary>
    private void CheckThrough(DancerIr ir, MotionIr clip)
    {
        var said = new HashSet<(int, int?)>();
        var moves = new InMoves();
        var found = new List<Diagnostic>();
        foreach (var (channel, segs) in ir.Tracks)
        {
            if (channel is Channels.Support or Channels.Face)
                continue;
            foreach (var seg in segs.Where(s => s.Ease == "through" && !s.Given))
            {
                bool goesOn = segs.Any(next => next != seg && next.Kind is not (SegKinds.Hold or SegKinds.Stay or SegKinds.Release)
                    && (Math.Abs(next.T0 - seg.T1) < Epsilon || clip.Loop && Math.Abs(next.T0 + clip.TotalBeats - seg.T1) < Epsilon) && next.T1 > next.T0 + Epsilon);
                if (!goesOn && seg.Src >= 0 && said.Add((seg.Src, seg.Word)))
                    moves.Say(found, "SH2017", DiagnosticSeverity.Warning, seg,
                        "'@through' passes a word on to the next one without stopping, and nothing goes on from this one at once (it is the last word, or `then` or `skip` follows): the part stops here all the same. Leave the mark off, or let the next word start here.");
            }
        }
        ReportAll(moves, found);
    }

    /// <summary>What a check found, with the beats of a word of a move put on it, each said once.</summary>
    private void ReportAll(InMoves moves, List<Diagnostic> found)
    {
        moves.Finish(found);
        foreach (var d in found)
            Report(d.Code, d.Severity, d.Span, d.Message);
    }

    private static List<Seg> Resolve(string channel, List<Raw> raws, MotionIr clip, double origin)
    {
        // The height is timed as a gesture is, over the whole of the word before (a plié over three beats
        // goes down for three beats); only the feet set out late (writing trial 19, DESIGN.md 78.4).
        bool feet = channel == Channels.Support, steps = feet;
        bool loop = clip.Loop && clip.TotalBeats > 0;
        double total = clip.TotalBeats;
        var tempos = TempoMap.Of(clip.Tempos, clip.Tempo);

        var spans = raws.Where(r => r.Seg.T1 - r.Seg.T0 > Epsilon).ToList();
        var ends = new List<double>(spans.Count * 2);
        foreach (var raw in spans)
        {
            ends.Add(raw.Seg.T0);
            ends.Add(raw.Seg.T1);
        }
        var bounds = ends.OrderBy(t => t).ToList();
        for (int i = bounds.Count - 1; i > 0; i--)
        {
            if (bounds[i] - bounds[i - 1] <= Epsilon)
                bounds.RemoveAt(i);
        }

        var runs = new List<(Raw Raw, double Start, double End)>();
        // The words that have the part at a moment, in the order they were written (`having`). The moments go forward,
        // so a word comes in once, when its time has begun, and goes out once, when it is over: every word is not
        // asked at every moment (DESIGN.md 120.14). The winner is found among them as it was among all.
        var byStart = new int[spans.Count];
        var began = new double[spans.Count];
        for (int k = 0; k < spans.Count; k++)
            (byStart[k], began[k]) = (k, spans[k].Seg.T0);
        Array.Sort(began, byStart);
        var having = new List<int>();
        int coming = 0;
        for (int i = 0; i + 1 < bounds.Count; i++)
        {
            double middle = (bounds[i] + bounds[i + 1]) / 2;
            while (coming < byStart.Length && began[coming] < middle)
            {
                int k = byStart[coming++];
                having.Insert(~having.BinarySearch(k), k);
            }
            int kept = 0;
            for (int h = 0; h < having.Count; h++)
            {
                if (middle < spans[having[h]].Seg.T1)
                    having[kept++] = having[h];
            }
            having.RemoveRange(kept, having.Count - kept);
            Raw? winner = null;
            foreach (int k in having)
            {
                if (winner is null || Beats(spans[k], winner))
                    winner = spans[k];
            }
            if (winner is null)
                continue;
            if (runs.Count > 0 && runs[^1].Raw.Order == winner.Order && Math.Abs(runs[^1].End - bounds[i]) <= Epsilon)
                runs[^1] = (runs[^1].Raw, runs[^1].Start, bounds[i + 1]);
            else
                runs.Add((winner, bounds[i], bounds[i + 1]));
        }

        var result = new List<Seg>();
        for (int i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            // What is before it in the row: in a loop, before the first is the last.
            (Raw Raw, double Start, double End)? before = i > 0 ? runs[i - 1]
                : loop ? (runs[^1].Raw, runs[^1].Start - total, runs[^1].End - total)
                : null;
            bool joined = before is { } b && b.End >= run.Start - Epsilon;
            // The word a loop wraps over its end goes on at the start: it is there already.
            if (joined && runs.Count > 1 && before!.Value.Raw.Order == run.Raw.Order)
                continue;
            bool starts = before is null && run.Start <= origin + Epsilon;   // the pose the score starts in
            if (feet && !starts && Math.Abs(run.Start - run.Raw.Start) > Epsilon)
                continue;

            var seg = run.Raw.Seg.Clone();
            (seg.At, seg.Until) = (run.Start, run.End);
            if (starts)
            {
                (seg.T0, seg.T1) = (0, 0);
                result.Add(seg);
                continue;
            }

            // No earlier than the word before it in its own row begins (a word after a long silence of its part).
            double floor = before is null ? 0 : joined ? before.Value.Start : before.Value.End;
            if (Math.Abs(run.Start - run.Raw.Start) <= Epsilon && run.Raw.Since < run.Start - Epsilon)
                floor = Math.Max(floor, run.Raw.Since);
            double room = run.Start - floor;
            double perSecond = TempoMap.BpmAt(tempos, Math.Max(0, (loop && run.Start <= Epsilon ? total : run.Start) - 1e-6)) / 60;
            double lead = seg.Kind == SegKinds.Hold ? 0
                : seg.Ease == "sharp" ? Math.Min(steps ? room / 2 : room, SharpSeconds * perSecond)
                // The weight moves over all of the word before, as the body and the arms do: a step is the foot's
                // own move, but a shift is the body's (DESIGN.md 87.4). A turn on the spot too: it is the body that
                // turns over the foot, and "two beats to face right" is written so (DESIGN.md 89).
                // (And the weight going onto the hands, the back, a knee: the whole body's way, DESIGN.md 128.)
                : steps && seg.Kind is SegKinds.Shift or SegKinds.Turn or SegKinds.Base or SegKinds.Go ? room
                // A step straight after a step is walking: the foot leaves the floor soon after the other lands
                // and swings through most of the word, and the body goes on over the feet without stopping
                // (DESIGN.md 90: both feet flat for half of every step, the body stopping and going, was a robot's walk).
                : steps && joined && Walks(seg) && Walks(before!.Value.Raw.Seg) ? Math.Min(room * WalkSwing, WalkSeconds * perSecond)
                : steps ? Math.Min(room / 2, StepSeconds * perSecond)
                : room;
            double t0 = run.Start - lead, t1 = run.Start;
            if (seg.Kind == SegKinds.Jump)
            {
                // It comes down on its beat: the bend and the air are before it (85% of a jump), the give after it.
                // A jump needs its time — the time in the air is how high it is — so it has what there is of the
                // word before, less what a jump before it needs to come down in, and of its own time as much after.
                double before0 = Math.Min(room, JumpSeconds * perSecond) * JumpBefore;
                // A height written takes the time it needs, and the rest of the word before is stood (DESIGN.md 83.4):
                // the air, h = g T^2 / 8, and the bend before it, as long as it is deep (84.5).
                if (seg.Rise is { } rise)
                    before0 = Math.Min(room, Motion.JumpShape.BeforeSeconds(rise) * perSecond);
                double after = Math.Min(run.End - run.Start, JumpSeconds * perSecond) * (1 - JumpBefore);
                (t0, t1) = (run.Start - before0, run.Start + after);
                seg.Land = before0 / (before0 + after);
            }
            // A leg let go (`skip` in its row) goes back to the steps over the time of the skip itself.
            if (seg.Kind == SegKinds.Release)
                (t0, t1) = (run.Start, run.End);
            // A loop's first step is already made at its start: the way back to it at the end, a way of standing
            // when the feet already stand so (trial 27: the stance step was taken again, the foot lifted 6 cm).
            if (loop && steps && seg.Kind == SegKinds.Step && seg.TurnDeg == 0 && run.Start <= origin + Epsilon)
                seg.Kept = floor + (t0 < -Epsilon ? total : 0);
            if (loop && t0 < -Epsilon)
                (t0, t1) = (t0 + total, t1 + total);
            (seg.T0, seg.T1) = (t0, t1);
            result.Add(seg);
        }
        return result.OrderBy(s => s.T0).ThenBy(s => s.T1).ToList();
    }

    // ---------------------------------------------------------------- words

    /// <summary>The one other dancer a figure's name stands for, or null with the reason reported.</summary>
    private string? OtherDancer(SyntaxToken figure, Ctx ctx)
    {
        if (ctx.Dancer == Nobody)
            return figure.Text;
        if (figure.Text == ctx.Dancer.Figure)
        {
            Error("SH1021", figure.Span, $"'{figure.Text}' is this role itself. A place on the own body is written without a name: hip, chest, shoulder ...");
            return null;
        }
        var dancers = _active.Where(d => d.Figure == figure.Text).ToList();
        if (dancers.Count == 1)
            return dancers[0].Id;
        Error("SH1021", figure.Span, dancers.Count == 0
            ? $"Nobody dances role '{figure.Text}' in this score."
            : $"Role '{figure.Text}' is danced by {dancers.Count} dancers, so which body is meant is not written.");
        return null;
    }


    private double? TurnArgument(SyntaxNode annotation, bool mirror)
    {
        var inner = Parts(annotation.Child(SyntaxKind.Arguments)?.Child(SyntaxKind.Target));
        if (inner is [{ Text: "left" or "right", Bracket: not null } side])
            return Turned(side, mirror);
        Error("SH1014", annotation.Span, "A turn made during a step is written with its side and its degrees: @turn(left(90)), @turn(right(180)).");
        return null;
    }

    /// <summary>`left(90)`: degrees to the left, positive (to the right, negative). Mirrored, the other way.</summary>
    private double? Turned(Part side, bool mirror)
    {
        if (Degrees(side.Bracket!, Vocabulary.MaxTurn, $"A turn is degrees, more than 0 and up to 1080: {side.Text}(90), {side.Text}(180), {side.Text}(360).") is not { } degrees)
            return null;
        if (degrees == 0)
        {
            Error("SH1013", side.Bracket!.Span, $"A turn of no degrees does nothing: take it out, or write how far, {side.Text}(90).");
            return null;
        }
        return (side.Text == "left") != mirror ? degrees : -degrees;
    }

    /// <summary>
    /// A word of the `hips` or the `shoulders` track: `left(20)`, `right(20)`, `center`. How far the
    /// line of the hips or the shoulders is turned from the way the feet face, on the floor: always
    /// written, since nothing says how far a turn of the hips goes by itself. The feet stay where they
    /// stand, so the hips turn no more than <see cref="Vocabulary.MaxHips"/> degrees, the shoulders no
    /// more than <see cref="Vocabulary.MaxShoulders"/>. How far the chest then turns on the hips depends
    /// on the lean, so its own limit is the solver's (SH2010).
    /// </summary>
    private Seg? BindTurned(string channel, List<Part> parts, bool mirror)
    {
        bool hips = channel == Channels.Hips;
        string what = hips ? "a turn of the hips" : "a turn of the shoulders";
        double max = hips ? Vocabulary.MaxHips : Vocabulary.MaxShoulders;
        string Form = hips
            ? "The hips turn `left(N)` or `right(N)`, N degrees from the feet up to 45, or are `center`: hips { right(20) left(10) center }"
            : "The shoulders turn `left(N)` or `right(N)`, N degrees from the feet up to 90, or are `center`: shoulders { right(40) left(30) center }";

        if (parts is [{ Text: "center", Bracket: null }])
            return new Seg { Kind = SegKinds.Turned, TurnDeg = 0 };
        if (parts is [{ Text: "left" or "right" } side])
        {
            if (side.Bracket is null)
            {
                Error("SH1013", side.Word.Span, $"How far: {side.Text}(20). {Form}");
                return null;
            }
            if (Degrees(side.Bracket, max, hips
                    ? "The hips turn up to 45 degrees over feet that stay where they stand (the shoulders can be further round: shoulders { left(75) }). To face another way, the feet turn: steps { turn.left(90) }"
                    : "The shoulders turn up to 90 degrees from feet that stay where they stand. To face another way, the feet turn: steps { turn.left(90) }") is not { } degrees)
                return null;
            return new Seg { Kind = SegKinds.Turned, TurnDeg = (side.Text == "left") != mirror ? degrees : -degrees };
        }

        var known = (hips ? Vocabulary.HipsWords : Vocabulary.ShouldersWords).Select(w => w.Name).Append(Vocabulary.Hold).Append(Vocabulary.Skip).Concat(_defs.Keys);
        Error("SH1012", parts[0].Word.Span, $"'{string.Join('.', parts.Select(p => p.Text))}' is not {what}. {Form}{Hint(parts[0].Text, known)}");
        return null;
    }

    /// <summary>
    /// A word of the `turnout` track: `out(80)`, `in(20)`, `parallel`. How far each leg is turned in
    /// its hip socket from the way the body faces, positive outward. Both legs alike, so a mirror
    /// changes nothing.
    /// </summary>
    private Seg? BindTurnout(List<Part> parts)
    {
        const string Form = "The legs turn `out(N)`, N degrees each up to 90, `in(N)` up to 45, or are `parallel`: turnout { parallel out(80) }";
        if (parts is [{ Text: "parallel", Bracket: null }])
            return new Seg { Kind = SegKinds.Turned, TurnDeg = 0 };
        if (parts is [{ Text: "out" or "in" } way])
        {
            bool outward = way.Text == "out";
            if (way.Bracket is null)
            {
                Error("SH1013", way.Word.Span, $"How far: {(outward ? "out(80) (a dancer's turnout; 45 for one who has not trained)" : "in(20)")}. {Form}");
                return null;
            }
            if (Degrees(way.Bracket, outward ? Vocabulary.MaxOut : Vocabulary.MaxIn, outward
                    ? "A leg turns out up to 90 degrees from the way the body faces (the two feet then in one line). To face another way, the feet turn: steps { turn.left(90) }"
                    : "A leg turns in up to 45 degrees.") is not { } degrees)
                return null;
            return new Seg { Kind = SegKinds.Turned, TurnDeg = outward ? degrees : -degrees };
        }

        var known = Vocabulary.TurnoutWords.Select(w => w.Name).Append(Vocabulary.Hold).Append(Vocabulary.Skip).Concat(_defs.Keys);
        Error("SH1012", parts[0].Word.Span, $"'{string.Join('.', parts.Select(p => p.Text))}' is not a turnout. {Form}{Hint(parts[0].Text, known)}");
        return null;
    }


    private const string FaceForm = "A face's word is its look, then the eyes: smile, smile(50), sad(40), surprised, neutral; eyes that stay (open, closed, closedLeft, closedRight) or shut and open again (winkLeft, winkRight, blink): smile(60).winkLeft, relaxed.closed.";

    /// <summary>
    /// A word of the face's row (DESIGN.md 131): a look (`smile`, `smile(50)`: percent of VRM's expression), then the
    /// eyes, or either alone: eyes that stay (`open`, `closed`, `closedLeft`, `closedRight`) in <see cref="Seg.Face"/>, or eyes that
    /// shut on the beat and open again by themselves (`winkLeft`, `winkRight`, `blink`) in <see cref="Seg.Wink"/> (DESIGN.md 142).
    /// A word is the whole face: what it does not say is at rest.
    /// </summary>
    private Seg? BindFace(List<Part> parts, List<SyntaxNode> annotations, bool mirror)
    {
        foreach (var annotation in annotations)
        {
            var name = annotation.Token(SyntaxKind.Identifier)!;
            if (name.Text != "mirror")
                Error("SH1010", name.Span, $"'@{name.Text}' is not for the face: a face changes in a moment, just before its beat, and takes only @mirror (the other eye winks).");
        }
        var face = new double[Vocabulary.FaceShapes.Length];
        bool eyes = false;
        double[]? wink = null;
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            bool look = Vocabulary.Has(Vocabulary.FaceLooks, part.Text), eye = Vocabulary.Has(Vocabulary.FaceEyes, part.Text);
            if (!look && !eye)
            {
                var known = Vocabulary.FaceLooks.Concat(Vocabulary.FaceEyes).Select(w => w.Name).Append(Vocabulary.Hold).Append(Vocabulary.Skip);
                Error("SH1012", part.Word.Span, $"'{part.Text}' is not a word of the face.{Hint(part.Text, known)} {FaceForm}");
                return null;
            }
            if (look && i > 0)
            {
                Error("SH1012", part.Word.Span, $"A face has one look, and it comes first: '{part.Text}' is {(eyes ? "after the eyes" : "a second")}. {FaceForm}");
                return null;
            }
            if (eye && eyes)
            {
                Error("SH1012", part.Word.Span, $"The eyes are said once: open, closed, closedLeft or closedRight (they stay so), or winkLeft, winkRight or blink (shut and open again). {FaceForm}");
                return null;
            }
            double share = 1;
            if (part.Bracket is not null)
            {
                if (part.Text == "neutral")
                {
                    Error("SH1012", part.Bracket.Span, "'neutral' is the face at rest and takes no brackets: less of a look is the look's own number, smile(30).");
                    return null;
                }
                if (Degrees(part.Bracket, 100, $"'{part.Text}' takes how much of it, in percent from 0 to 100: {part.Text}(50).") is not { } percent)
                    return null;
                share = percent / 100;
            }
            if (look)
            {
                if (Vocabulary.LookShape(part.Text) is >= 0 and var shape)
                    face[shape] = share;
                continue;
            }
            eyes = true;
            // Eyes that stay (5 the dancer's left eye, 6 the right: a mirrored dancer shuts the other), or eyes that shut
            // on the beat and open again by themselves (a wink, a blink: DESIGN.md 142).
            bool brief = part.Text is "winkLeft" or "winkRight" or "blink";
            bool left = part.Text is "closed" or "blink" || (part.Text is "winkLeft" or "closedLeft") != mirror && part.Text != "open";
            bool right = part.Text is "closed" or "blink" || (part.Text is "winkRight" or "closedRight") != mirror && part.Text != "open";
            if (brief)
            {
                wink = [left ? share : 0, right ? share : 0];
                continue;
            }

            if (left)
                face[5] = share;
            if (right)
                face[6] = share;
        }
        return new Seg { Kind = SegKinds.Face, Face = face, Wink = wink };
    }

    private static bool IsHandRow(string[] channels)
    {
        foreach (string channel in channels)
        {
            if (channel is not (Channels.LeftHand or Channels.RightHand))
                return false;
        }
        return channels.Length > 0;
    }

    private const string HandForm = "A hand's word is its shape, then any finger of its own, then which way the fingers point and the palm faces: fist, open.palm(up), fist.index(0), spread.fingers(up).palm(fwd), count(3).";

    /// <summary>
    /// A word of a hand's row (DESIGN.md 126): the shape of the fingers (`fist`, `count(3)`), fingers of their own after
    /// it (`fist.index(0)`), then which way the fingers point and the palm faces (`fingers(up)`, `palm(fwd)`), as an
    /// arm's direction. A word is the whole hand: what it does not say is the relaxed hand, turned as the arm has it.
    /// </summary>
    private Seg? BindHand(string channel, List<Part> parts, bool mirror)
    {
        int side = channel == Channels.LeftHand ? 1 : -1;
        string arm = side == 1 ? Channels.LeftArm : Channels.RightArm;
        var shape = Vocabulary.ShapeOfHand("relaxed")!.Value;
        double[]? fingers = null, palm = null;
        int stage = 0;   // 0 the shape, 1 the fingers of their own, 2 fingers(...), 3 palm(...)
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (Vocabulary.Has(Vocabulary.HandShapes, part.Text))
            {
                if (i > 0)
                {
                    Error("SH1012", part.Word.Span, $"A hand has one shape, and it comes first: '{part.Text}' is a second. {HandForm}");
                    return null;
                }
                int count = 0;
                if (part.Text == "count")
                {
                    const string form = "'count' takes the number of fingers held up, 0 to 5: count(3).";
                    if (part.Bracket is null || BracketNumber(part.Bracket, form) is not { } read)
                    {
                        if (part.Bracket is null)
                            Error("SH1013", part.Word.Span, form);
                        return null;
                    }
                    if (read.Unit != "" || read.Value < 0 || read.Value > 5 || Math.Abs(read.Value - Math.Round(read.Value)) > Epsilon)
                    {
                        Error("SH1013", part.Bracket.Span, form);
                        return null;
                    }
                    count = (int)Math.Round(read.Value);
                }
                else if (part.Bracket is not null)
                {
                    Error("SH1012", part.Bracket.Span, $"'{part.Text}' takes no brackets: a finger of its own comes after it (fist.index(0)), and only `count` takes a number (count(3)).");
                    return null;
                }
                shape = Vocabulary.ShapeOfHand(part.Text, count)!.Value;
                continue;
            }
            if (Vocabulary.Has(Vocabulary.Fingers, part.Text))
            {
                if (stage > 1)
                {
                    Error("SH1012", part.Word.Span, $"A finger of its own comes before `fingers(…)` and `palm(…)`. {HandForm}");
                    return null;
                }
                stage = 1;
                string form = $"'{part.Text}' takes how far it is closed, in degrees from 0 (straight) to 90 (into the fist): {part.Text}(0), {part.Text}(45).";
                if (part.Bracket is null)
                {
                    Error("SH1013", part.Word.Span, form);
                    return null;
                }
                if (Degrees(part.Bracket, 90, form) is not { } closed)
                    return null;
                shape = part.Text switch
                {
                    "thumb" => shape with { Thumb = closed },
                    "index" => shape with { Index = closed },
                    "middle" => shape with { Middle = closed },
                    "ring" => shape with { Ring = closed },
                    _ => shape with { Little = closed },
                };
                continue;
            }
            if (Vocabulary.Has(Vocabulary.HandTurns, part.Text))
            {
                int own = part.Text == "fingers" ? 2 : 3;
                if (stage >= own)
                {
                    Error("SH1012", part.Word.Span, $"`fingers(…)` and `palm(…)` come each once, the fingers first. {HandForm}");
                    return null;
                }
                stage = own;
                if (part.Inner is not { Count: > 0 } pointing)
                {
                    Error("SH1013", part.Bracket?.Span ?? part.Word.Span, part.Text == "fingers"
                        ? "'fingers' says which way the fingers point, as an arm's direction in brackets: fingers(up), fingers(fwd.up(30)), fingers(side)."
                        : "'palm' says which way the palm faces, as an arm's direction in brackets: palm(up), palm(fwd), palm(across), palm(down).");
                    return null;
                }
                if (LimbDirection(arm, side, pointing, mirror, inBrackets: true) is not { } way)
                    return null;
                if (part.Text == "fingers")
                    fingers = [way.X, way.Y, way.Z];
                else
                    palm = [way.X, way.Y, way.Z];
                continue;
            }
            var known = Vocabulary.HandShapes.Concat(Vocabulary.Fingers).Concat(Vocabulary.HandTurns).Select(w => w.Name).Append(Vocabulary.Hold).Append(Vocabulary.Skip);
            Error("SH1012", part.Word.Span, Vocabulary.Has(Vocabulary.Directions, part.Text) || Vocabulary.Has(Vocabulary.Poles, part.Text) || Vocabulary.Has(Vocabulary.Anchors, part.Text)
                ? $"'{part.Text}' is where an arm goes: that is the arm's row (arms, leftArm, rightArm). A hand's row says what the hand does there. {HandForm}"
                : $"'{part.Text}' is not a word of a hand.{Hint(part.Text, known)} {HandForm}");
            return null;
        }
        if (fingers is not null && palm is not null && Math.Abs(fingers[0] * palm[0] + fingers[1] * palm[1] + fingers[2] * palm[2]) > 0.97)
        {
            Report("SH2011", DiagnosticSeverity.Warning, parts[^1].Bracket!.Span,
                "The palm is sent the way the fingers themselves point, so which way it faces is not said. A palm faces square to its fingers: fingers(up).palm(fwd), fingers(fwd).palm(down).");
        }
        return new Seg
        {
            Kind = SegKinds.Hand,
            Shape = [shape.Thumb, shape.Index, shape.Middle, shape.Ring, shape.Little, shape.Spread],
            Fingers = fingers,
            Palm = palm,
        };
    }

    private static string ShapeExample(string shape) => shape switch
    {
        "bent" => "fwd.up(25).bent, fwd.bent(40)",
        "elbow" => "fwd.down(15).bent(40).elbow(side)",
        "knee" => "back.up(20).bent.knee(side.up)",
        "round" => "torso { up.fwd(10).round }",
        "tilt" => "head { fwd.tilt(left(15)) }",
        _ => "arms { up.body }",
    };

    /// <summary>Brackets after the second of two directions: how far round from the first toward it.</summary>
    private const string Between = "Brackets say how many degrees a direction is from the first word toward the second: fwd.left(30) is 30 degrees to the left of straight ahead, an arm's fwd.across(15) a little across (0 to 90; without brackets it is 45).";

    /// <summary>How a direction is written, for the errors that say so.</summary>
    private const string DirectionForm = "A direction is one word (fwd, back, side, across; left or right for the torso and the head), or two with the degrees from the first toward the second in brackets (fwd.left(30); 45 without), and then up or down with the degrees above or below level (fwd.up(30), side.down(20); 45 without). up or down alone is straight up or down; up.fwd(10) is 10 degrees forward of upright.";

    /// <summary>
    /// A target of a gesture track: a direction (or a place, or a place on another figure), then the
    /// shape it arrives in — `bent`, `elbow(…)` or `knee(…)`, `round`, `body`, in that order.
    /// </summary>
    private Seg? BindGesture(string channel, List<Part> parts, List<SyntaxNode> annotations, bool mirror, Ctx ctx)
    {
        int side = channel is Channels.LeftArm or Channels.LeftLeg ? 1 : channel is Channels.RightArm or Channels.RightLeg ? -1 : 0;
        bool isArm = channel is Channels.LeftArm or Channels.RightArm;
        bool isLimb = side != 0;
        bool isLeg = isLimb && !isArm;

        // `stay`: as `then`, but the hand keeps its place in the room, not its place from the shoulder.
        if (parts is [{ Text: Vocabulary.Stay } stay])
        {
            if (!isArm)
            {
                Error("SH1010", stay.Word.Span, "'stay' is for an arm: the hand stays where it is in the room (on a counter, a rail) while the body moves. Anything else holds as it is with `then`.");
                return null;
            }
            if (stay.Bracket is not null)
            {
                Error("SH1012", stay.Bracket.Span, "'stay' takes no brackets: the hand stays where its word before put it.");
                return null;
            }
            return new Seg { Kind = SegKinds.Stay };
        }

        // The shape words close the target, each once and in their order.
        // (An arm's `knee` with no bracket is a place, the hand on the knee; a leg's `knee(…)` is the shape word.)
        int split = parts.FindIndex(p => Vocabulary.Has(Vocabulary.Shapes, p.Text) && !(isArm && p.Text == "knee" && p.Bracket is null));
        var head = split < 0 ? parts : parts.Take(split).ToList();
        var shapes = split < 0 ? [] : parts.Skip(split).ToList();
        if (head.Count == 0)
        {
            Error("SH1013", parts[0].Word.Span, $"'{parts[0].Text}' says the shape a direction arrives in, so it comes after one: {ShapeExample(parts[0].Text)}.");
            return null;
        }

        double? bend = null, tilt = null, point = null;
        double[]? jointPole = null, facing = null;
        TextSpan poleSpan = default;
        Part? bentPart = null;
        bool body = false, round = false;
        int last = -1;
        foreach (var shape in shapes)
        {
            int order = Vocabulary.ShapeOrder(shape.Text);
            if (order < 0)
            {
                Error("SH1012", shape.Word.Span, $"After the shape words ({string.Join(", ", Vocabulary.Shapes.Select(w => w.Name))}) nothing else comes: '{shape.Text}' belongs before them, in the direction.");
                return null;
            }
            if (order <= last)
            {
                Error("SH1012", shape.Word.Span, "The shape words come each once, in this order: bent, elbow or knee, pointed or flexed, facing, round, tilt, body. fwd.down(15).bent(40).elbow(side)");
                return null;
            }
            last = order;
            if (shape.Bracket is not null && shape.Text is "round" or "body" or "pointed" or "flexed")
            {
                Error("SH1012", shape.Bracket.Span, $"'{shape.Text}' takes no brackets.");
                return null;
            }
            switch (shape.Text)
            {
                case "bent":
                    if (!isLimb)
                    {
                        Error("SH1010", shape.Word.Span, "'bent' is for an arm or a leg (a torso bows with its direction, and rounds its back with 'round').");
                        return null;
                    }
                    bentPart = shape;
                    bend = Vocabulary.DefaultBend;
                    if (shape.Bracket is { } amount)
                    {
                        if (Degrees(amount, Vocabulary.MaxBend, "'bent' takes how many degrees the elbow or the knee bends, 0 to 150: bent(40). Without brackets it is a right angle, 90.") is not { } degrees)
                            return null;
                        bend = degrees;
                    }
                    break;
                case "elbow" or "knee":
                    if (shape.Text == "elbow" ? !isArm : !isLeg)
                    {
                        Error("SH1010", shape.Word.Span, shape.Text == "elbow"
                            ? (isLeg ? "'elbow' is for an arm; a leg says knee(...)." : "'elbow' is for an arm.")
                            : (isArm ? "'knee' is for a leg in the air; an arm says elbow(...)." : "'knee' is for a leg in the air: rightLeg { back.up(20).bent.knee(side.up) }. Knees under the weight bend the way the feet point (turnout)."));
                        return null;
                    }
                    if (shape.Inner is not { Count: > 0 } pointing)
                    {
                        Error("SH1013", shape.Word.Span, $"'{shape.Text}' says which way the {shape.Text} points, as a direction in brackets: {ShapeExample(shape.Text)}");
                        return null;
                    }
                    if (LimbDirection(channel, side, pointing, mirror, inBrackets: true) is not { } way)
                        return null;
                    jointPole = [way.X, way.Y, way.Z];
                    poleSpan = shape.Bracket!.Span;
                    break;
                case "pointed" or "flexed":
                    if (!isLeg)
                    {
                        Error("SH1010", shape.Word.Span, $"'{shape.Text}' is for a leg in the air: rightLeg {{ fwd.down(45).{shape.Text} }}. (A hand's shape is its own row: hands {{ open }}.)");
                        return null;
                    }
                    if (point is not null)
                    {
                        Error("SH1012", shape.Word.Span, "A foot is pointed or flexed, not both: fwd.down(45).pointed, fwd.flexed.");
                        return null;
                    }
                    point = shape.Text == "pointed" ? 1 : -1;
                    break;
                case "facing":
                {
                    if (channel != Channels.Torso)
                    {
                        Error("SH1010", shape.Word.Span, "'facing' is for the torso off the feet: torso { down.facing(fwd) } (which way the chest faces). A hand's palm is its own row's: hands { open.palm(fwd) }.");
                        return null;
                    }
                    if (shape.Inner is not { Count: > 0 } toward)
                    {
                        Error("SH1013", shape.Bracket?.Span ?? shape.Word.Span, "'facing' says which way the chest faces, as a direction in brackets: down.facing(fwd), fwd.facing(up), left.facing(fwd).");
                        return null;
                    }
                    if (LimbDirection(channel, 0, toward, mirror, inBrackets: true) is not { } faces)
                        return null;
                    facing = [faces.X, faces.Y, faces.Z];
                    poleSpan = shape.Bracket!.Span;
                    break;
                }
                case "round":
                    if (channel != Channels.Torso)
                    {
                        Error("SH1010", shape.Word.Span, "'round' is for the torso: torso { up.fwd(10).round }");
                        return null;
                    }
                    round = true;
                    break;
                case "tilt":
                {
                    if (channel != Channels.Head)
                    {
                        Error("SH1010", shape.Word.Span, "'tilt' is for the head: head { fwd.tilt(left(15)) } (the left ear toward the left shoulder). A torso leans sideways with its direction: torso { up.left(10) }.");
                        return null;
                    }
                    const string form = "'tilt' says the side the head tilts to and the degrees from level, in brackets: tilt(left(15)), tilt(right(10)); tilt(left(0)) holds the eyes level. Up to 45.";
                    if (shape.Inner is not [{ Text: "left" or "right", Bracket: not null } toward])
                    {
                        Error("SH1013", shape.Bracket?.Span ?? shape.Word.Span, form);
                        return null;
                    }
                    if (Degrees(toward.Bracket!, Vocabulary.MaxTilt, form) is not { } degrees)
                        return null;
                    tilt = (toward.Text == "left") != mirror ? degrees : -degrees;
                    break;
                }
                case "body":
                    if (!isLimb && channel != Channels.Head)
                    {
                        Error("SH1010", shape.Word.Span, "'body' is for an arm, a leg or the head (measured from the chest instead of the room): arms { up.body }. The torso's own direction is always the room's.");
                        return null;
                    }
                    body = true;
                    break;
            }
        }

        string joined = string.Join('.', head.Select(p => p.Text));
        // `neighbor.hand`: whoever stands next to this dancer on the arm's side (a role of that name is that role).
        bool toNeighbor = head[0].Word.Kind == SyntaxKind.Identifier && head[0].Text == Vocabulary.Neighbor && !_figures.ContainsKey(head[0].Text);
        bool toFigure = toNeighbor || (head[0].Word.Kind == SyntaxKind.Identifier && _figures.ContainsKey(head[0].Text));
        bool isPlace = isArm ? Vocabulary.Has(Vocabulary.Anchors, joined) : isLeg && Vocabulary.Has(Vocabulary.LegAnchors, joined);
        if ((toFigure || isPlace) && head.FirstOrDefault(p => p.Bracket is not null) is { Bracket: { } number })
        {
            Error("SH1012", number.Span, "A place takes no number. " + Between);
            return null;
        }
        if ((toFigure || isPlace) && (bentPart is not null || body || round || point is not null))
        {
            var wrong = shapes.First(p => p.Text is "bent" or "body" or "round" or "pointed" or "flexed");
            if (wrong.Text is "pointed" or "flexed")
            {
                Error("SH1010", wrong.Word.Span, $"'{joined}' is a place the toe is sent to: the foot is pointed there by itself, and takes no '{wrong.Text}'.");
                return null;
            }
            Error("SH1010", wrong.Word.Span, $"'{joined}' is a place: how far the {(isArm ? "elbow" : "knee")} bends follows from it, and it is where it is. Only which way the {(isArm ? "elbow" : "knee")} points can be said: {joined}.{(isArm ? "elbow" : "knee")}(side).");
            return null;
        }

        if (toFigure)
        {
            // b.hand.high: the height at which two hands that reach for each other meet.
            if (head.Count is not (2 or 3))
            {
                Error("SH1012", head[0].Word.Span, toNeighbor
                    ? "A place on the neighbour is `neighbor` and the place: neighbor.hand, neighbor.hand.high, neighbor.shoulder."
                    : "A place on another dancer is its role and the place: b.hand, b.head.");
                return null;
            }
            double? meet = null;
            if (head.Count == 3)
            {
                meet = head[2].Text switch { "low" => -1, "mid" => 0, "high" => 1, _ => null };
                if (meet is null || Vocabulary.HandSide(head[1].Text, 1) == 0 || !isArm)
                {
                    Error("SH1012", head[2].Word.Span, "Only an arm reaching for a hand takes a height, for where two hands meet: b.hand.high (a high five), b.hand.mid, b.hand.low.");
                    return null;
                }
            }
            if (toNeighbor && !isArm)
            {
                Error("SH1012", head[0].Word.Span, "'neighbor' is for an arm: whoever stands next to the dancer on that arm's side (leftArm { neighbor.hand }). The head looks at a dancer by its role (head { b.head }), or a way (head { fwd.left(60) }).");
                return null;
            }
            if (!isArm && channel != Channels.Head)
            {
                Error("SH1012", head[0].Word.Span, "A place on another dancer is for an arm (reach it) or the head (look at it).");
                return null;
            }
            var places = toNeighbor ? Vocabulary.NeighborParts : Vocabulary.Parts;
            if (!Vocabulary.Has(places, head[1].Text))
            {
                Error("SH1012", head[1].Word.Span, $"'{head[1].Text}' is not a place on {(toNeighbor ? "the neighbour" : "a dancer")}.{Hint(head[1].Text, places.Select(w => w.Name))}");
                return null;
            }
            if (toNeighbor)
                return new Seg { Kind = SegKinds.Reach, Neighbor = true, Part = head[1].Text, Level = meet, Pole = jointPole };
            // Mirrored, the arm is the other one, and so is the hand it was sent to.
            string part = mirror ? head[1].Text switch { "leftHand" => "rightHand", "rightHand" => "leftHand", var same => same } : head[1].Text;
            return OtherDancer(head[0].Word, ctx) is { } other ? new Seg { Kind = SegKinds.Reach, Target = other, Part = part, Level = meet, Pole = jointPole, Tilt = tilt } : null;
        }

        if (isPlace)
            return new Seg { Kind = SegKinds.Anchor, Anchor = joined, Pole = jointPole };

        // `side.floor`: a leg straight out that way with its toe on the floor (a tendu). It stands
        // where `up` / `down` would, and how far down follows from the height of the hip.
        bool floor = head.Count > 1 && head[^1].Text == Vocabulary.Floor;
        if (head.Any(p => p.Text == Vocabulary.Floor))
        {
            var word = head.First(p => p.Text == Vocabulary.Floor);
            // (An arm's hand on the floor, DESIGN.md 128: `down.floor` under the shoulder is said too.)
            string? wrong = !isLimb ? "'floor' is for a leg (rightLeg { side.floor }: out to the side, the toe on the floor, a tendu) or an arm (arms { side.floor }: the hand on the floor out to the side)."
                : !floor ? "'floor' closes a direction, where up or down would be: side.floor, fwd.floor, back.floor, fwd.side(30).floor."
                : word.Bracket is not null ? "'floor' takes no brackets: how far down the limb goes follows from how high it hangs."
                : isArm && head is [{ Text: "down" }, _] ? null
                : head.Any(p => p.Text is "up" or "down") ? "'floor' is instead of up or down: side.floor, not side.down.floor."
                : isArm && (body || point is not null) ? "A hand on the floor takes bent and elbow only: side.floor.bent(40)."
                : isArm ? null
                : body || point is not null ? "A leg to the floor has its toe on the floor, the foot pointed along the shin: side.floor takes no body, pointed or flexed. (Its knee may bend: back.floor.bent(60), the toe resting behind.)"
                : null;
            if (wrong is not null)
            {
                Error("SH1012", word.Word.Span, wrong);
                return null;
            }
            head = head.Take(head.Count - 1).ToList();
        }

        if (LimbDirection(channel, side, head, mirror, inBrackets: false) is not { } direction)
            return null;

        // Only the part of the pointing square to the limb's line counts: along the line there is none.
        if (jointPole is { } p && Math.Abs(p[0] * direction.X + p[1] * direction.Y + p[2] * direction.Z) > 0.97)
        {
            string joint = isArm ? "elbow" : "knee";
            Report("SH2011", DiagnosticSeverity.Warning, poleSpan,
                $"The {joint} is sent the way the {(isArm ? "arm" : "leg")} itself points, so which way it bends is not said. Point it square to the {(isArm ? "arm" : "leg")}: for a {(isArm ? "hand" : "foot")} out to the side, {joint}(up), {joint}(back) or {joint}(fwd).");
        }

        // A leg sent (nearly) straight down stands on the floor: the solver gives it to the feet and the
        // height, and its knee and its bend are not read. (Same bound as the solver's IsDown.)
        if (isLeg && !body && direction.Y < -0.95 && (bend is > 0 || jointPole is not null))
        {
            Report("SH2014", DiagnosticSeverity.Warning, bentPart?.Word.Span ?? poleSpan,
                "A leg sent down stands on the floor, so its knee is not bent from here. A standing knee bends with the height: height { low(8cm) }. To hold the foot off the floor, send it a little away from down: down.fwd(20).bent.");
        }

        return new Seg
        {
            Kind = SegKinds.Dir,
            Dir = [direction.X, direction.Y, direction.Z],
            Bend = bend,
            Pole = jointPole,
            Body = body,
            Round = round,
            Tilt = tilt,
            Floor = floor,
            Point = point,
            Facing = facing,
        };
    }

    /// <summary>
    /// The words of a direction, as a unit vector in the dancer's frame (x left, y up, z forward):
    /// one horizontal word, or two with the degrees from the first toward the second in a bracket on
    /// the second (45 without); then `up` / `down` with the degrees above or below level (45 without).
    /// `up` or `down` alone is straight up or down, and `up.fwd(10)` 10 degrees from upright toward fwd.
    /// `side` is the part's own side. In the brackets of `elbow(…)` / `knee(…)` it says where a joint
    /// points, so no pose or move fits there.
    /// </summary>
    private Vec3? LimbDirection(string channel, int side, List<Part> parts, bool mirror, bool inBrackets)
    {
        bool isLimb = side != 0;
        bool isArm = channel is Channels.LeftArm or Channels.RightArm;

        // Each word: a horizontal direction (its x and z), or up / down.
        var flats = new List<(Part Part, double X, double Z)>();
        var verticals = new List<Part>();
        foreach (var part in parts)
        {
            switch (part.Text)
            {
                case "fwd": flats.Add((part, 0, 1)); break;
                case "back": flats.Add((part, 0, -1)); break;
                case "side" or "across":
                    if (!isLimb)
                    {
                        Error("SH1011", part.Word.Span, $"'{part.Text}' is for an arm or a leg; the {channel} says left or right.");
                        return null;
                    }
                    flats.Add((part, part.Text == "side" ? side : -side, 0));
                    break;
                case "left" or "right":
                    if (isLimb)
                    {
                        bool outward = (part.Text == "left") == (side == 1);
                        Error("SH1011", part.Word.Span,
                            $"An arm or a leg says side or across, so that both sides can be written alike. Here '{part.Text}' is '{(outward ? "side" : "across")}'.");
                        return null;
                    }
                    flats.Add((part, (part.Text == "left") != mirror ? 1 : -1, 0));
                    break;
                case "up" or "down":
                    verticals.Add(part);
                    break;
                case "low" or "mid" or "high":
                    Error("SH1012", part.Word.Span, $"A direction goes up or down: fwd.up, fwd.down (45 degrees), fwd.up(30); level is the direction alone. ('{part.Text}' is a height: height {{ {part.Text} }}, b.hand.{part.Text}.)");
                    return null;
                default:
                    if (part.Word.Kind == SyntaxKind.Number)
                    {
                        Error("SH1013", part.Word.Span, $"Degrees go in brackets after the word they belong to: fwd.up(30), side.down(20), fwd.left(30). {DirectionForm}");
                        return null;
                    }
                    var directions = Vocabulary.Directions.Concat(Vocabulary.Poles).Select(w => w.Name);
                    if (inBrackets)
                    {
                        Error("SH1012", part.Word.Span, $"'{part.Text}' is not a direction. Which way a joint points is written as a direction: side, back, fwd.down, side.up.{Hint(part.Text, directions)}");
                        return null;
                    }
                    var known = directions.Append(Vocabulary.Hold).Append(Vocabulary.Skip).Concat(_defs.Keys);
                    if (isArm)
                        known = known.Concat(Vocabulary.Anchors.Select(w => w.Name));
                    else if (isLimb)
                        known = known.Concat(Vocabulary.LegAnchors.Select(w => w.Name));
                    Error("SH1012", part.Word.Span, $"'{part.Text}' is not a direction, a place, or a pose or move of this file.{Hint(part.Text, known)}");
                    return null;
            }
        }

        const string Amount = "Brackets in a direction are degrees, from 0 to 90: fwd.left(30), fwd.up(30), up.fwd(10).";
        bool Bad(Part part)
        {
            Error("SH1013", part.Bracket?.Span ?? part.Word.Span, DirectionForm);
            return true;
        }

        // up or down alone: straight up or down.
        if (parts is [{ Text: "up" or "down" } pole])
        {
            if (pole.Bracket is not null && Bad(pole))
                return null;
            return new Vec3(0, pole.Text == "up" ? 1 : -1, 0);
        }

        // up.fwd(10): from straight up (or down) toward one horizontal word.
        if (parts is [{ Text: "up" or "down" } from, var toward] && flats.Count == 1)
        {
            if (from.Bracket is not null && Bad(from))
                return null;
            double off = 45;
            if (toward.Bracket is { } b)
            {
                if (Degrees(b, 90, Amount) is not { } d)
                    return null;
                off = d;
            }
            double radians = off * Math.PI / 180, sign = from.Text == "up" ? 1 : -1;
            return new Vec3(flats[0].X, 0, flats[0].Z) * Math.Sin(radians) + Vec3.Up * (sign * Math.Cos(radians));
        }

        // fwd, fwd.left(30), fwd.up(30), fwd.left(30).up(10): horizontal words first, then one vertical.
        int horizontal = flats.Count;
        if (horizontal is < 1 or > 2 || verticals.Count > 1 || parts.Count != horizontal + verticals.Count
            || verticals.Count == 1 && parts[^1].Text is not ("up" or "down")
            || parts.Take(horizontal).Any(p => p.Text is "up" or "down"))
        {
            Error("SH1013", parts[0].Word.Span, DirectionForm);
            return null;
        }
        if (flats[0].Part.Bracket is not null)
        {
            Error("SH1013", flats[0].Part.Bracket!.Span, $"The first word of a direction takes no degrees: the degrees go on the word it turns toward, fwd.left(30), fwd.up(30). {DirectionForm}");
            return null;
        }
        double x = flats[0].X, z = flats[0].Z;
        if (horizontal == 2)
        {
            var (second, x2, z2) = flats[1];
            if (Math.Abs(flats[0].X * x2 + flats[0].Z * z2) > 1e-9)
            {
                Error("SH1013", second.Word.Span, $"'{flats[0].Part.Text}' and '{second.Text}' are not at right angles, so there is nothing between them to turn through. {Between}");
                return null;
            }
            double round = 45;
            if (second.Bracket is { } b)
            {
                if (Degrees(b, 90, Between) is not { } d)
                    return null;
                round = d;
            }
            double r = round * Math.PI / 180;
            (x, z) = (x * Math.Cos(r) + x2 * Math.Sin(r), z * Math.Cos(r) + z2 * Math.Sin(r));
        }
        double elevation = 0;
        if (verticals.Count == 1)
        {
            var vertical = verticals[0];
            double degrees = 45;
            if (vertical.Bracket is { } b)
            {
                if (Degrees(b, 90, Amount) is not { } d)
                    return null;
                degrees = d;
            }
            elevation = (vertical.Text == "up" ? 1 : -1) * degrees * Math.PI / 180;
        }
        var flat = new Vec3(x, 0, z).Normalized();
        return flat * Math.Cos(elevation) + Vec3.Up * Math.Sin(elevation);
    }

    /// <summary>
    /// A word of the `steps` track: what the feet do on the floor. A step names its foot
    /// (`leftFoot.fwd`), and how far it goes in a bracket on its direction (`leftFoot.fwd(0.3m)`).
    /// The height the body stands at is the `height` track's, never a step's.
    /// </summary>
    private Seg? BindSupport(List<Part> parts, List<SyntaxNode> annotations, bool mirror, bool free, Ctx ctx)
    {
        var words = parts.Select(p => p.Word).ToList();
        double turn = 0;
        SyntaxToken? turnWord = null;
        foreach (var annotation in annotations)
        {
            var name = annotation.Token(SyntaxKind.Identifier)!;
            if (name.Text == "turn")
            {
                turnWord = name;
                turn = TurnArgument(annotation, mirror) ?? 0;
            }
        }

        var head = words[0];
        var rest = parts.Skip(1).ToList();
        string Side(string word) => mirror ? (word == "left" ? "right" : word == "right" ? "left" : word) : word;
        string Foot(string word) => word == "leftFoot" ? Side("left") : Side("right");

        if (turnWord is not null && head.Text is not ("leftFoot" or "rightFoot" or "jump" or "hop" or "leap"))
            Error("SH1010", turnWord.Span, "'@turn(...)' is for a step or a jump. A turn on the spot is a word of its own: turn.left(90)");
        // A height is the height track's.
        if (parts.FirstOrDefault(p => p.Text is "low" or "mid" or "high") is { Word: { } level })
        {
            Error("SH1012", level.Span, $"How high the body stands is a row of its own, kept until it is changed: height {{ {level.Text} }}. A step only puts a foot down.");
            return null;
        }
        // Brackets in steps: metres (how far), or the degrees of a turn.
        bool BracketsOnly(params string[] allowed)
        {
            foreach (var part in parts)
            {
                if (part.Bracket is { } stray && !allowed.Contains(part.Text))
                {
                    Error("SH1012", stray.Span, $"'{part.Text}' takes no brackets here.");
                    return false;
                }
            }
            return true;
        }

        // How far a written direction goes: its bracket in metres, or what it goes without one.
        double? Distance(Part part, double unwritten, string example)
        {
            if (part.Bracket is null)
                return unwritten;
            return Metres(part.Bracket, $"How far is written in metres: {example}.");
        }

        switch (head.Text)
        {
            case "together" or "stand":
            {
                // The free foot closes to the supporting one: touching (`together`), or at the width one stands at (`stand`).
                if (!BracketsOnly())
                    return null;
                if (rest.Count > 0)
                {
                    Error("SH1012", rest[0].Word.Span, $"'{head.Text}' is one word: the free foot closes to the other one.");
                    return null;
                }
                return new Seg { Kind = SegKinds.Together, Spread = head.Text == "stand" ? Rig.Stance : null };
            }

            case "turn":
                if (parts is [_, { Text: "left" or "right", Bracket: not null } side])
                    return Turned(side, mirror) is { } degrees ? new Seg { Kind = SegKinds.Turn, TurnDeg = degrees } : null;
                if (parts is [_, { Bracket: null } figure] && _figures.ContainsKey(figure.Text))
                    return OtherDancer(figure.Word, ctx) is { } other ? new Seg { Kind = SegKinds.Turn, Target = other } : null;
                Error("SH1014", head.Span, "A turn is written with its side and its degrees: turn.left(90), turn.right(180). To face another dancer: turn.b (its role)");
                return null;

            case "jump" or "hop" or "leap":
            {
                // Which foot it lands on: both (`jump`), the one it stands on (`hop`), the one that carries no weight (`leap`).
                // Where to: the figure's own place, fwd, back, left, right, from where it takes off.
                string lands = head.Text switch { "jump" => "both", "hop" => "same", _ => "other" };
                double unwritten = head.Text switch { "jump" => 0.4, "hop" => 0.25, _ => 0.8 };
                var seg = new Seg { Kind = SegKinds.Jump, TurnDeg = turn, Lands = lands };
                if (parts[0].Bracket is not null)
                {
                    Error("SH1012", parts[0].Bracket!.Span, $"How far goes on the way it goes: {head.Text}.fwd(0.6m).");
                    return null;
                }
                for (int at = 0; at < rest.Count; at++)
                {
                    var part = rest[at];
                    string example = $"{head.Text}.{part.Text}(0.6m)";
                    switch (part.Text)
                    {
                        case "place":
                            if (part.Bracket is not null && !BracketsOnly())
                                return null;
                            break;
                        case "leftFoot" or "rightFoot" when head.Text == "jump":
                        {
                            // The stance it lands in, as a step would stand: everything after the foot is that step's (DESIGN.md 127).
                            if (part.Bracket is not null)
                            {
                                Error("SH1012", part.Bracket.Span, $"How far goes on the way the foot goes: jump.{part.Text}.fwd(0.08m).across(0.13m).");
                                return null;
                            }
                            // (How high and the beats may still come after it: they are no step's words.)
                            var stance = new Seg { Dx = Rig.Stance };
                            var after = rest.Skip(at + 1).ToList();
                            if (!StepWay(part.Text, after.Where(p => p.Text is not ("up" or "beat")).ToList(), stance))
                                return null;
                            (seg.Foot, seg.StanceDx, seg.StanceDz) = (Foot(part.Text), stance.Dx, stance.Dz);
                            rest = [.. rest.Take(at + 1), .. after.Where(p => p.Text is "up" or "beat")];
                            break;
                        }
                        case "beat" when head.Text == "jump":
                        {
                            const string form = "'beat' takes how many times the legs beat in the air, 1 to 3: jump.beat, jump.change.beat(2).";
                            int beats = 1;
                            if (part.Bracket is not null)
                            {
                                if (BracketNumber(part.Bracket, form) is not { } read)
                                    return null;
                                if (read.Unit != "" || read.Value < 1 || read.Value > 3 || Math.Abs(read.Value - Math.Round(read.Value)) > Epsilon)
                                {
                                    Error("SH1013", part.Bracket.Span, form);
                                    return null;
                                }
                                beats = (int)Math.Round(read.Value);
                            }
                            seg.Beats = beats;
                            break;
                        }
                        case "fwd" or "back":
                            if (Distance(part, unwritten, example) is not { } along)
                                return null;
                            seg.Dz = part.Text == "fwd" ? along : -along;
                            break;
                        case "left" or "right":
                            if (Distance(part, head.Text == "leap" ? 0.6 : unwritten, example) is not { } aside)
                                return null;
                            seg.Dx = Side(part.Text) == "left" ? aside : -aside;
                            break;
                        case "up":
                            // How high it rises is the time it takes (DESIGN.md 83.4): written, it takes that time.
                            if (part.Bracket is null)
                            {
                                Error("SH1012", part.Word.Span, $"How high is written with it: {head.Text}.up(5cm). Without `up` the time before the {head.Text} decides.");
                                return null;
                            }
                            if (Metres(part.Bracket, $"How high is written in metres: {head.Text}.up(5cm).") is not { } rise)
                                return null;
                            if (rise <= 0 || rise > MaxRise)
                            {
                                Error("SH1012", part.Bracket.Span, FormattableString.Invariant($"A {head.Text} rises more than nothing and at most {MaxRise:0.##} m: {head.Text}.up(5cm)."));
                                return null;
                            }
                            seg.Rise = rise;
                            break;
                        case "apart" or "together" or "stand" when head.Text == "jump":
                            if (part.Text == "apart")
                            {
                                if (Distance(part, 0.6, "jump.apart(0.6m)") is not { } wide)
                                    return null;
                                seg.Spread = wide;
                            }
                            else
                            {
                                if (part.Bracket is not null && !BracketsOnly())
                                    return null;
                                seg.Spread = part.Text == "stand" ? Rig.Stance : -1;   // -1: touching, as `together` closes
                            }
                            break;
                        case "change" when head.Text == "jump":
                            if (part.Bracket is not null && !BracketsOnly())
                                return null;
                            seg.Change = true;
                            break;
                        default:
                            var ways = head.Text == "jump" ? new[] { "place", "fwd", "back", "left", "right", "up", "apart", "stand", "together", "change", "beat", "leftFoot", "rightFoot" } : ["place", "fwd", "back", "left", "right", "up"];
                            Error("SH1012", part.Word.Span, part.Text is "beat" or "leftFoot" or "rightFoot"
                                ? $"Only a jump onto both feet takes '{part.Text}': jump.{(part.Text == "beat" ? "beat" : part.Text + ".fwd(0.08m).across(0.13m)")}."
                                : $"A {head.Text} goes {string.Join(", ", ways)}.{Hint(part.Text, ways)}");
                            return null;
                    }
                }
                if (seg.Change && seg.Spread is not null)
                {
                    Error("SH1012", head.Span, "'change' lands the feet as they stood, mirrored; 'apart', 'stand' and 'together' set them side by side. Write one of them.");
                    return null;
                }
                if (seg.StanceDx is not null && (seg.Change || seg.Spread is not null))
                {
                    Error("SH1012", head.Span, "A foot after `jump` says the whole stance it lands in (jump.rightFoot.fwd(0.08m).across(0.13m)): 'change', 'apart', 'stand' and 'together' are other ways to say it. Write one of them.");
                    return null;
                }
                return seg;
            }

            case "hands" or "leftHand" or "rightHand" or "head" or "back" or "front" or "seat" or "knees" or "leftKnee" or "rightKnee" or "feet":
            {
                // What carries the weight when the feet do not (DESIGN.md 128), put on the floor from where the weight was.
                if (parts[0].Bracket is not null)
                {
                    Error("SH1012", parts[0].Bracket!.Span, $"How far goes on the way it goes: {head.Text}.fwd(0.5m).");
                    return null;
                }
                string onto = head.Text switch
                {
                    "leftHand" => Side("left") + "Hand",
                    "rightHand" => Side("right") + "Hand",
                    "leftKnee" => Side("left") + "Knee",
                    "rightKnee" => Side("right") + "Knee",
                    _ => head.Text,
                };
                var seg = new Seg { Kind = SegKinds.Base, Base = onto };
                foreach (var part in rest)
                {
                    string example = $"{head.Text}.{part.Text}(0.5m)";
                    switch (part.Text)
                    {
                        case "place":
                            if (part.Bracket is not null && !BracketsOnly())
                                return null;
                            break;
                        case "fwd" or "back":
                            if (Distance(part, 0.5, example) is not { } along)
                                return null;
                            seg.Dz = part.Text == "fwd" ? along : -along;
                            break;
                        case "left" or "right":
                            if (Distance(part, 0.5, example) is not { } aside)
                                return null;
                            seg.Dx = Side(part.Text) == "left" ? aside : -aside;
                            break;
                        default:
                            Error("SH1012", part.Word.Span, $"'{head.Text}' is put place (where the weight is), fwd, back, left or right of it: {head.Text}.fwd(0.5m).{Hint(part.Text, ["place", "fwd", "back", "left", "right"])}");
                            return null;
                    }
                }
                return seg;
            }

            case "go":
            {
                // go.NAME: walk to this dancer's own place in the formation NAME, and stand there on the beat (DESIGN.md 132).
                // go.ROLE (DESIGN.md 151): walk up to the dancer of that role and stand face to face with it.
                const string Form = "'go' names where to walk to: a formation, go.vee (formation vee { alice at -1 0  bob at 1 0 }), go.home (each dancer's own `at`), or another dancer by its role, go.b (face to face with b, 0.9 m apart; go.b(1.2m)).";
                bool toDancer = rest.Count > 0 && !_formations.ContainsKey(rest[0].Text) && rest[0].Text != Vocabulary.Home && _figures.ContainsKey(rest[0].Text);
                if (rest.Count == 0 || parts[0].Bracket is not null || (rest[0].Bracket is not null && !toDancer))
                {
                    Error("SH1012", (parts[0].Bracket ?? (rest.Count > 0 ? rest[0].Bracket : null))?.Span ?? head.Span, Form);
                    return null;
                }
                var named = rest[0];
                (double X, double Z) to = default;
                string? goTo = null;
                double? goApart = null;
                if (toDancer)
                {
                    if (OtherDancer(named.Word, ctx) is not { } other)
                        return null;
                    goTo = other;
                    goApart = Vocabulary.GoApart;
                    if (named.Bracket is not null)
                    {
                        string howFar = $"The bracket after the dancer is how far apart the two stand on arriving, in metres, 0.3 to 5: go.{named.Text}(1.2m).";
                        if (Metres(named.Bracket, howFar) is not { } apart)
                            return null;
                        if (apart < 0.3 || apart > 5)
                        {
                            Error("SH1013", named.Bracket.Span, howFar);
                            return null;
                        }
                        goApart = apart;
                    }
                }
                else if (_formations.TryGetValue(named.Text, out var places))
                {
                    if (ctx.Dancer == Nobody)
                        to = (0, 0);
                    else if (!places.TryGetValue(ctx.Dancer.Id, out to))
                    {
                        Error("SH1045", named.Word.Span, $"Formation '{named.Text}' has no place for {ctx.Dancer.Id}, who dances this row: add `{ctx.Dancer.Id} at X Z` to it.");
                        return null;
                    }
                }
                else if (named.Text == Vocabulary.Home)
                {
                    to = (ctx.Dancer.X, ctx.Dancer.Z);
                }
                else
                {
                    Error("SH1045", named.Word.Span, $"No formation is named '{named.Text}'.{Hint(named.Text, _formations.Keys.Append(Vocabulary.Home))} {Form}");
                    return null;
                }
                var seg = goTo is null ? new Seg { Kind = SegKinds.Go, ToX = to.X, ToZ = to.Z } : new Seg { Kind = SegKinds.Go, GoTo = goTo, GoApart = goApart };
                foreach (var part in rest.Skip(1))
                {
                    switch (part.Text)
                    {
                        case "right" or "left" when seg.Bow is null && seg.BowAside is null:
                            if (Distance(part, 0.5, $"go.{named.Text}.{part.Text}(0.5m)") is not { } aside)
                                return null;
                            seg.BowAside = part.Text == "right" ? aside : -aside;
                            break;
                        case "front" or "back" when seg.Bow is null && seg.BowAside is null:
                            if (Distance(part, 0.5, $"go.{named.Text}.{part.Text}(0.5m)") is not { } bow)
                                return null;
                            seg.Bow = part.Text == "front" ? bow : -bow;
                            break;
                        case "steps" when seg.Steps is null:
                        {
                            string form = $"'steps' takes how many steps the walk is made of, 2 to 64, the last one closing the feet: go.{named.Text}.steps(8).";
                            if (part.Bracket is null)
                            {
                                Error("SH1013", part.Word.Span, form);
                                return null;
                            }
                            if (BracketNumber(part.Bracket, form) is not { } read)
                                return null;
                            if (read.Unit != "" || read.Value < 2 || read.Value > 64 || Math.Abs(read.Value - Math.Round(read.Value)) > Epsilon)
                            {
                                Error("SH1013", part.Bracket.Span, form);
                                return null;
                            }
                            seg.Steps = (int)Math.Round(read.Value);
                            break;
                        }
                        default:
                            Error("SH1012", part.Word.Span, $"After the formation's name a 'go' takes front or back (the way there bows toward the audience or upstage, to pass someone: go.{named.Text}.front(0.5m)), or right or left (it bows to the walker's own right or left: go.{named.Text}.right(0.7m)), and steps(N) (how many steps), each once.{Hint(part.Text, Vocabulary.GoWords.Select(w => w.Name))}");
                            return null;
                    }
                }
                return seg;
            }

            case "shift":
                if (!BracketsOnly())
                    return null;
                if (rest.Count == 1 && Vocabulary.Has(Vocabulary.ShiftWords, rest[0].Text))
                    return new Seg { Kind = SegKinds.Shift, Foot = Side(rest[0].Text) };
                Error("SH1012", head.Span, "The weight shifts over a foot or between them: shift.left, shift.right, shift.center.");
                return null;

            case "lift" or "land":
            {
                if (!free)
                {
                    Error("SH1022", head.Span, head.Text == "lift"
                        ? "Only a free body can hang in the air: lift(0.4m)@free, or free on the dancer line. A jump that obeys gravity is: jump"
                        : "'land' brings a free body back to the floor; it follows a lift.");
                    return null;
                }
                var seg = new Seg { Kind = head.Text == "lift" ? SegKinds.Lift : SegKinds.Land };
                foreach (var part in rest)
                {
                    string example = $"{head.Text}{(head.Text == "lift" ? "(0.4m)" : "")}.{part.Text}(0.4m)";
                    switch (part.Text)
                    {
                        case "place": break;
                        case "fwd" or "back":
                            if (Distance(part, 0.4, example) is not { } along)
                                return null;
                            seg.Dz = part.Text == "fwd" ? along : -along;
                            break;
                        case "left" or "right":
                            if (Distance(part, 0.4, example) is not { } aside)
                                return null;
                            seg.Dx = Side(part.Text) == "left" ? aside : -aside;
                            break;
                        default:
                            Error("SH1012", part.Word.Span, $"A {head.Text} goes place, fwd, back, left or right.{Hint(part.Text, ["place", "fwd", "back", "left", "right"])}");
                            return null;
                    }
                }
                if (head.Text == "lift")
                {
                    const string HowHigh = "A lift says how high the feet are above the floor, in metres: lift(0.4m), lift(40cm)";
                    if (parts[0].Bracket is null)
                    {
                        Error("SH1013", head.Span, HowHigh);
                        return null;
                    }
                    if (Metres(parts[0].Bracket!, HowHigh) is not { } height)
                        return null;
                    seg.Height = height;
                }
                else if (parts[0].Bracket is not null)
                {
                    Error("SH1012", parts[0].Bracket!.Span, "'land' comes down to the floor: it takes no height.");
                    return null;
                }
                return seg;
            }

            case "leftFoot" or "rightFoot":
            {
                var seg = new Seg { Kind = SegKinds.Step, Foot = Foot(head.Text), Dx = Rig.Stance, TurnDeg = turn, Stance = ctx.Stance };
                if (parts[0].Bracket is not null)
                {
                    Error("SH1012", parts[0].Bracket!.Span, $"How far goes on the way the foot goes: {head.Text}.fwd(0.3m).");
                    return null;
                }
                return StepWay(head.Text, rest, seg) ? seg : null;
            }

            case "left" or "right" when rest.Count > 0 && Vocabulary.Has(Vocabulary.StepDirections, rest[0].Text):
                Error("SH1012", head.Span, $"A step names its foot: {head.Text}Foot.{string.Join('.', rest.Select(p => p.Text))}. ('{head.Text}' is always a direction: jump.{head.Text}, turn.{head.Text}(90).)");
                return null;

            case "both":
                Error("SH1012", head.Span, "How high the body stands is a row of its own, kept until it is changed: height { low }, height { low(30cm) }, height { mid }, height { high }.");
                return null;
        }

        var heads = Vocabulary.Feet.Concat(Vocabulary.SupportActions).Concat(Vocabulary.Bases).Select(w => w.Name).Append(Vocabulary.Hold).Append(Vocabulary.Skip).Concat(_defs.Keys);
        string hintText = Vocabulary.Has(Vocabulary.Directions, head.Text) || Vocabulary.Has(Vocabulary.Poles, head.Text)
            ? $" A step names its foot first: leftFoot.{head.Text}, rightFoot.{head.Text}."
            : Hint(head.Text, heads);
        Error("SH1012", head.Span, $"'{head.Text}' is not something the feet do.{hintText}");
        return null;

        // Where a foot is put from the other one: the words after `leftFoot` / `rightFoot`, into Dx and Dz. A step's
        // own, and the stance a jump lands in (`jump.rightFoot.fwd(0.08m).across(0.13m)`, DESIGN.md 127).
        bool StepWay(string foot, List<Part> ways, Seg seg)
        {
            bool crossed = false, back = false, measured = false;
            foreach (var part in ways)
            {
                string example = $"{foot}.{part.Text}(0.3m)";
                switch (part.Text)
                {
                    case "place":
                        if (part.Bracket is not null && !BracketsOnly())
                            return false;
                        break;
                    case "fwd" or "back":
                        if (Distance(part, Rig.Stride, example) is not { } along)
                            return false;
                        seg.Dz += part.Text == "fwd" ? along : -along;
                        back |= part.Text == "back";
                        measured |= part.Bracket is not null;
                        break;
                    case "side":
                        // How far apart the feet land.
                        if (Distance(part, Rig.Stance + Rig.SideStep, $"{foot}.side(0.5m) (the feet 0.5 m apart)") is not { } apart)
                            return false;
                        seg.Dx = apart;
                        break;
                    case "across":
                        // How far the feet cross: the foot goes that far past the other one's line, as `side`
                        // says how far apart they are. Each word measures its own way (DESIGN.md 81.2).
                        if (Distance(part, Rig.Cross, $"{foot}.fwd(0.08m).across(0.13m) (0.08 m in front, crossed 0.13 m)") is not { } cross)
                            return false;
                        seg.Dx = -cross;
                        crossed = true;
                        break;
                    default:
                        Error("SH1012", part.Word.Span, part.Word.Kind == SyntaxKind.Number
                            ? $"How far is written in metres in brackets: {foot}.fwd(0.3m)."
                            : $"'{part.Text}' is not a step direction.{Hint(part.Text, Vocabulary.StepDirections.Select(w => w.Name))}");
                        return false;
                }
            }
            // A crossing foot goes just in front of the other one, or with `back` just behind
            // it: a cross is not a stride. (`fwd.across` is a full stride that crosses; `fwd(0.08m).across` a fifth.)
            if (crossed && seg.Dz == 0 && !measured)
                seg.Dz = Rig.CrossAhead;
            else if (crossed && back && !measured)
                seg.Dz = -Rig.CrossAhead;
            return true;
        }
    }

    /// <summary>
    /// A word of the `height` track: how high the body stands on its feet, kept until it is changed.
    /// `low` bends the knees, the hips <see cref="Rig.LowDrop"/> lower (or as far as its bracket says),
    /// `mid` stands straight, `high` on the toes.
    /// </summary>
    private Seg? BindHeight(List<Part> parts)
    {
        const string Form = "The height is low (the knees bent, the hips 16 cm lower), low(30cm) for 30 cm lower, mid (the knees soft), straight (the legs straight), high (on the toes), or pointe (on their tips): height { low mid high }";
        if (parts is [{ Text: "mid" or "high" or "straight" or "pointe" } level])
        {
            if (level.Bracket is not null)
            {
                Error("SH1012", level.Bracket.Span, $"Only low says how far: low(30cm). {Form}");
                return null;
            }
            // (`pointe`: the ankles as far above demi-pointe as the tips of the toes put them, Rig.PointeRise over HighRise.)
            return new Seg { Kind = SegKinds.Level, Level = level.Text == "high" ? 1 : level.Text == "pointe" ? Rig.PointeRise / Rig.HighRise : 0, Straight = level.Text != "mid" };
        }
        if (parts is [{ Text: "low" } low])
        {
            double drop = Rig.LowDrop;
            if (low.Bracket is { } bracket)
            {
                if (Metres(bracket, $"How far down the hips go, in centimetres or metres: low(30cm). {Form}") is not { } metres)
                    return null;
                if (metres <= 0 || metres > 0.6)
                {
                    Error("SH1013", bracket.Span, "The hips go down from a little (low(5cm)) to a deep crouch (low(60cm)).");
                    return null;
                }
                drop = metres;
            }
            return new Seg { Kind = SegKinds.Level, Level = -drop / Rig.LowDrop };
        }
        if (parts is [{ Text: "sit" } sit])
        {
            double seat = Rig.Chair;
            if (sit.Bracket is { } bracket)
            {
                if (Metres(bracket, "How high the seat is above the floor, in centimetres or metres: sit(0.45m) is a chair, sit(0.35m) a sofa, sit(0.7m) a bar stool.") is not { } metres)
                    return null;
                if (metres < Rig.LowestSeat - 1e-9 || metres > Rig.HighestSeat + 1e-9)
                {
                    Error("SH1013", bracket.Span, "A seat is from 0.1 m (a low step) to 0.8 m (a high stool) above the floor: the feet stay on the floor. A chair is sit(0.45m).");
                    return null;
                }
                seat = metres;
            }
            return new Seg { Kind = SegKinds.Level, Level = 0, Seat = seat };
        }
        var known = Vocabulary.Levels.Select(w => w.Name).Append(Vocabulary.Hold).Append(Vocabulary.Skip).Concat(_defs.Keys);
        Error("SH1012", parts[0].Word.Span, $"'{string.Join('.', parts.Select(p => p.Text))}' is not a height. {Form} Sitting is sit(0.45m), the height of the seat.{Hint(parts[0].Text, known)}");
        return null;
    }


    /// <summary>
    /// SH2001. A part sent to the exact opposite of where it is can get there by any way
    /// round, so the source does not say what the movement is. (Writing a half-circle through
    /// its middle is also how a notator writes it.)
    /// </summary>
    private void CheckOppositeTargets(DancerIr dancer, bool loop)
    {
        var moves = new InMoves();
        var found = new List<Diagnostic>();
        foreach (var (channel, segs) in dancer.Tracks)
        {
            if (channel is Channels.Support or Channels.Height)
                continue;
            double[]? previous = channel switch
            {
                Channels.Torso => [0, 1, 0],
                Channels.Head => [0, 0, 1],
                _ => [0, -1, 0],
            };
            // A loop follows itself: it starts where it ends.
            if (loop && segs.LastOrDefault(s => s.Kind != SegKinds.Hold) is { } last)
                previous = last.Dir;
            foreach (var seg in segs)
            {
                if (seg.Kind is SegKinds.Anchor or SegKinds.Reach)
                {
                    previous = null;
                }
                else if (seg.Kind == SegKinds.Dir)
                {
                    var dir = seg.Dir!;
                    // The pose a score starts in (`:0`) is not gone to: there is no way round to write.
                    if (seg.T1 - seg.T0 > Epsilon && previous is not null && previous[0] * dir[0] + previous[1] * dir[1] + previous[2] * dir[2] < -0.98)
                    {
                        moves.Say(found, "SH2001", DiagnosticSeverity.Warning, seg,
                            $"This target is the exact opposite of where the part is ({channel}), so the way round is not written. Add a target in between: one that is neither end (fwd or side between down and up; up or down between fwd and back).");
                    }
                    previous = dir;
                }
            }
        }
        ReportAll(moves, found);
    }
}
