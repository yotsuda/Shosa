using Shosa.Core.Semantics;
using Shosa.Core.Syntax;

namespace Shosa.Core.Motion;

/// <summary>
/// <see cref="MotionIr"/> to <see cref="MotionClip"/>: the part that corresponds to engraving.
/// The source says WHAT each part does; this decides how the body gets there — where a
/// stepping foot lands and how high it lifts, how the weight travels between the feet, how
/// far the pelvis must sink for both legs to reach, where elbows and knees go.
///
/// A deliberately plain first version: closed-form curves and two-bone IK, no physics and no
/// learned model. It answers "can the vocabulary be solved into watchable movement at all",
/// and it reports what it had to force (SH2xxx), which is what an author — a person or an AI —
/// needs in order to fix the source.
/// </summary>
public static class Solver
{
    private const double MaxHandSpeed = 10;   // m/s; a fast punch
    private const double MaxFootSpeed = 12;   // m/s; a snap kick
    private const double OffFeetFaster = 1.6; // times that for a foot carried by a body off its feet (DESIGN.md 128)

    /// <summary>
    /// Whether unwritten rows are given the small movements of a living body (DESIGN.md 94). On for every
    /// use; the tests of the other rules turn it off for the process, to measure poses exactly, and the tests
    /// of this one turn it back on for themselves with <see cref="Life(bool)"/>.
    /// </summary>
    public static bool LifeByDefault { get; set; } = true;
    private static readonly AsyncLocal<bool?> LifeHere = new();
    internal static bool LifeOn => LifeHere.Value ?? LifeByDefault;
    private static readonly AsyncLocal<bool?> FollowHere = new();
    /// <summary>Whether the body follows through (DESIGN.md 153) where life is on.</summary>
    internal static bool FollowOn => FollowHere.Value ?? true;

    /// <summary>
    /// Following through on or off for what this flow of execution solves, until the result is disposed: off only to
    /// compare a clip with and without it (the tests, the tools in out\follow). A score's `life 0%` turns all of life off.
    /// </summary>
    public static IDisposable Follow(bool on)
    {
        var before = FollowHere.Value;
        FollowHere.Value = on;
        return new Restore(() => FollowHere.Value = before);
    }

    /// <summary>Life on or off for what this flow of execution solves, until the result is disposed.</summary>
    public static IDisposable Life(bool on)
    {
        var before = LifeHere.Value;
        LifeHere.Value = on;
        return new Restore(() => LifeHere.Value = before);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
    /// <summary>A clip with everything it has straight from the IR, and no figures yet.</summary>
    private static MotionClip Head(MotionIr ir)
    {
        var clip = new MotionClip
        {
            Name = ir.Name,
            Title = ir.Title,
            Fps = ir.Fps,
            Tempo = ir.Tempo,
            BeatsPerBar = ir.BeatsPerBar,
            Tempos = [.. TempoMap.Of(ir.Tempos, ir.Tempo)],
            Meters = [.. Bars.Of(ir.Meters, ir.BeatsPerBar, ir.BeatUnit)],
            TotalBeats = ir.TotalBeats,
            Loop = ir.Loop,
            Inplace = ir.Inplace,
            Sections = ir.Sections,
            Music = ir.Music,
        };
        foreach (var mark in ir.Marks)
            clip.Marks.Add(new ClipMark(mark.Beat, Math.Round(clip.SecondsAt(mark.Beat), 4), mark.Name, mark.Dancer, mark.Section, mark.Play));
        return clip;
    }

    /// <summary>Which word is being performed when, for every dancer in turn: the one thing of a clip that says where its words are in the text.</summary>
    private static void Spans(MotionIr ir, MotionClip clip)
    {
        foreach (var dancer in ir.Dancers)
        {
            foreach (var (channel, segs) in dancer.Tracks)
            {
                foreach (var seg in segs)
                {
                    // When its word is the one being performed: from the beat it is written at, for its length
                    // (an IR written by hand may say only when the part moves).
                    var (from, until) = seg.Until > seg.At ? (seg.At, seg.Until) : (seg.T0, seg.T1);
                    clip.Spans.Add(new ClipSpan(from, until, seg.Src, seg.Len, dancer.Id, channel));
                }
            }
        }
    }

    /// <summary>
    /// The clip of an IR that differs from one already solved only in where its words are in the text (a
    /// comment was edited, a line added above): the figures of <paramref name="solved"/> as they are — the
    /// same objects, which is how whoever comes after knows nothing moved — under a head and spans of this
    /// IR's (DESIGN.md 120.8). The caller is the one who knows the two IRs are the same otherwise.
    /// </summary>
    public static MotionClip Moved(MotionIr ir, MotionClip solved)
    {
        var clip = Head(ir);
        clip.Figures.AddRange(solved.Figures);
        Spans(ir, clip);
        return clip;
    }

    /// <summary>A solver for every dancer of a clip, built, and told the beats of the frames.</summary>
    private static Dictionary<string, FigureSolver> Solvers(MotionIr ir, double beatsPerFrame, double[] beatOfFrame)
    {
        var solvers = new Dictionary<string, FigureSolver>();
        foreach (var dancer in ir.Dancers)
            solvers[dancer.Id] = new FigureSolver(dancer, ir, beatsPerFrame, id => solvers.GetValueOrDefault(id), () => solvers.Values);
        foreach (var dancer in ir.Dancers)
            solvers[dancer.Id].Build();
        // Dancers who walk to their places (`go`, DESIGN.md 132) and would walk into someone go round: known only
        // now that everybody's way is, so they are built again with their ways bowed.
        // (And dancers who walk up to another, `go.b`: where the other is was its `at` until it was built. DESIGN.md 151.)
        var bows = Passing(solvers);
        if (bows.Count > 0 || solvers.Values.Any(s => s.WalksUpTo))
        {
            foreach (var dancer in ir.Dancers)
                solvers[dancer.Id] = new FigureSolver(dancer, ir, beatsPerFrame, id => solvers.GetValueOrDefault(id), () => solvers.Values) { Bows = bows };
            foreach (var dancer in ir.Dancers)
                solvers[dancer.Id].Build();
        }
        foreach (var dancer in ir.Dancers)
            solvers[dancer.Id].SolvedAt(beatOfFrame);
        return solvers;
    }

    /// <summary>How near two dancers' middles may come while one walks to its place before its way is bowed round the other, metres.</summary>
    private const double GoClear = 0.7;

    /// <summary>
    /// The ways of `go` that are bowed to pass someone, and how (the middle of the way put aside by that much). A
    /// walk is in the way when its line comes nearer than <see cref="GoClear"/> to another dancer on the way,
    /// nearer than they are at either end of it (two who walk side by side are not in each other's way).
    /// First each such walk keeps to its own right, as people passing in a corridor do: the same rule for
    /// everyone, so two who change places pass each other, and three who cross in the middle go round it; someone
    /// who is not walking is passed on the side away from them. Then, walk by walk in the order of the dancers, a
    /// way is put to the other side, or made straight or wider, where that leaves everybody clearer (one who walks
    /// across the end of another's short way). A way the writer bowed (`go.vee.front`) is the writer's: it is not
    /// touched, and the others go round it.
    /// </summary>
    private static Dictionary<Seg, Vec3> Passing(Dictionary<string, FigureSolver> solvers)
    {
        var bows = new Dictionary<Seg, Vec3>();
        var walks = new List<(FigureSolver Who, Seg Go, double T0, double T1, Vec3 From, Vec3 Along, Vec3 Right)>();
        foreach (var solver in solvers.Values)
        {
            foreach (var w in solver.Went)
            {
                var along = w.To - w.From;
                walks.Add((solver, w.Go, w.T0, w.T1, w.From, along, along.Length > 1e-6 ? -Vec3.Left(Math.Atan2(along.X, along.Z)) : default));
            }
        }
        if (solvers.Count < 2 || walks.Count == 0)
            return bows;

        const int Samples = 32;
        var aside = new Vec3[walks.Count];
        for (int i = 0; i < walks.Count; i++)
            aside[i] = FigureSolver.GoWritten(walks[i].Go, walks[i].Along);

        // Where a dancer's middle is at a beat: on its walk as it is bowed now, or where it was solved to be.
        Vec3 Where(FigureSolver who, double t)
        {
            for (int i = 0; i < walks.Count; i++)
            {
                var w = walks[i];
                if (w.Who == who && t >= w.T0 - 1e-9 && t <= w.T1 + 1e-9 && w.T1 > w.T0)
                {
                    double u = (t - w.T0) / (w.T1 - w.T0);
                    return w.From + w.Along * u + aside[i] * FigureSolver.GoBow(u);
                }
            }
            return who.WeightAt(t);
        }

        // How far one walk is in someone's way: by how much it comes nearer than it may, and where on the way.
        (double Short, double At, Vec3 Gap) InTheWay(int i, FigureSolver other)
        {
            var w = walks[i];
            double nearest = double.MaxValue, at = 0, first = 0, last = 0;
            Vec3 gap = default;
            for (int k = 0; k <= Samples; k++)
            {
                double u = (double)k / Samples, t = w.T0 + (w.T1 - w.T0) * u;
                var between = Where(other, t) - Where(w.Who, t);
                double d = between.Length;
                if (k == 0) first = d;
                if (k == Samples) last = d;
                if (d < nearest)
                    (nearest, at, gap) = (d, u, between);
            }
            return (Math.Max(0, Math.Min(GoClear, Math.Min(first, last) - 0.1) - nearest), at, gap);
        }

        double Cost()
        {
            double cost = 0;
            for (int i = 0; i < walks.Count; i++)
            {
                foreach (var other in solvers.Values)
                {
                    if (other != walks[i].Who)
                    {
                        double shortBy = InTheWay(i, other).Short;
                        cost += shortBy * shortBy;
                    }
                }
                cost += 0.002 * aside[i].Dot(aside[i]);   // of two ways as clear, the straighter
            }
            return cost;
        }

        // Each walk that is in someone's way keeps to its right; round someone who stays, to the side they are not on.
        var free = new List<int>();
        var first = new Vec3[walks.Count];
        for (int i = 0; i < walks.Count; i++)
        {
            var w = walks[i];
            if (w.Go.Bow is not null || w.Go.BowAside is not null || w.Along.Length < 0.3)
                continue;
            foreach (var other in solvers.Values)
            {
                if (other == w.Who)
                    continue;
                var (shortBy, at, gap) = InTheWay(i, other);
                if (shortBy <= 0)
                    continue;
                double side = gap.Dot(w.Right), shape = Math.Max(0.36, FigureSolver.GoBow(at));
                var their = walks.Where(x => x.Who == other && x.T0 < w.T1 - 1e-6 && x.T1 > w.T0 + 1e-6 && x.Along.Length >= 0.3).Select(x => (Vec3?)x.Along.Normalized()).FirstOrDefault();
                Vec3 round;
                if (their is { } theirWay)
                {
                    double meeting = (w.Along.Normalized() - theirWay).Length / 2;   // the sine of half the angle their ways meet at
                    round = w.Right * (GoClear / (2 * Math.Max(0.5, meeting)));
                }
                else
                {
                    round = (side > 0.05 ? -w.Right : w.Right) * Math.Min(1, (GoClear - Math.Abs(side)) / shape);
                }
                if (round.Length > first[i].Length)
                    first[i] = round;
            }
            if (first[i].Length > 1e-6)
                free.Add(i);
        }
        foreach (int i in free)
            aside[i] = first[i];

        // Then whatever leaves everybody clearer, one walk at a time.
        double cost = Cost();
        for (int sweep = 0; sweep < 6 && cost > 1e-6; sweep++)
        {
            bool better = false;
            foreach (int i in free)
            {
                foreach (double h in new[] { 0, 0.3, -0.3, 0.6, -0.6, 0.9, -0.9 })
                {
                    var was = aside[i];
                    aside[i] = walks[i].Right * h;
                    double tried = Cost();
                    if (tried < cost - 1e-4)
                        (cost, better) = (tried, true);
                    else
                        aside[i] = was;
                }
            }
            if (!better)
                break;
        }

        foreach (int i in free)
        {
            if (aside[i].Length > 1e-6)
                bows[walks[i].Go] = aside[i];
        }
        return bows;
    }


    /// <summary>
    /// A figure at one frame: its joints (as the clip has them: `inPlace` taken out), what was wrong there, the way
    /// it faces, where its body really is (before `inPlace`), and the two rows of the clip.
    /// </summary>
    private readonly record struct Posed(Vec3[] Pose, PoseProblems Problems, double Facing, Body Body, float[] Data, float[] Turns, Vec3[] Written, float[]? Hands = null);

    /// <param name="travel">`inPlace`: the travel taken out over the clip; else nothing.</param>
    private static Posed PoseFrame(FigureSolver solver, MotionIr ir, double t, Vec3 travel)
    {
        var pose = solver.Pose(t, out var problems, out var written);
        var body = new Body(pose[Rig.Head], pose[Rig.Chest], pose[Rig.Waist], pose[Rig.Pelvis],
            [pose[Rig.LHip], pose[Rig.LKnee], pose[Rig.LAnkle]], [pose[Rig.RHip], pose[Rig.RKnee], pose[Rig.RAnkle]]);
        if (ir.Inplace && ir.TotalBeats > 0)
        {
            var back = travel * (t / ir.TotalBeats);
            for (int j = 0; j < pose.Length; j++)
            {
                pose[j] -= back;
                written[j] -= back;
            }
        }

        var data = new float[pose.Length * 3];
        for (int j = 0; j < pose.Length; j++)
        {
            data[j * 3] = (float)Math.Round(pose[j].X, 4);
            data[j * 3 + 1] = (float)Math.Round(pose[j].Y, 4);
            data[j * 3 + 2] = (float)Math.Round(pose[j].Z, 4);
        }

        Span<Quat> rotations = stackalloc Quat[Skeleton.Bones.Length];
        // The hands, where a row writes them (DESIGN.md 126): the fingers a row of the clip, the wrists in the rotations.
        Skeleton.HandTurn leftHand = default, rightHand = default;
        float[]? hands = null;
        if (solver.WritesHands || solver.JoinsHands)
        {
            (leftHand, rightHand, hands) = solver.HandsAt(t);
            if (!solver.WritesHands)
                hands = null;
        }
        Skeleton.Rotations(pose, rotations, leftHand, rightHand, problems.HipsUp);
        var turns = new float[rotations.Length * 4];
        for (int b = 0; b < rotations.Length; b++)
        {
            turns[b * 4] = (float)rotations[b].X;
            turns[b * 4 + 1] = (float)rotations[b].Y;
            turns[b * 4 + 2] = (float)rotations[b].Z;
            turns[b * 4 + 3] = (float)rotations[b].W;
        }
        return new Posed(pose, problems, solver.FacingAt(t), body, data, turns, written, hands);
    }

    /// <summary>
    /// How many frames of a figure one processor finds when a clip's frames are found on several at once; null for
    /// the solver's own choice (a short clip on one). For the tests, and for `tools\perf` to compare: whatever it is,
    /// every number comes out the same.
    /// </summary>
    public static int? FramesAtOnce { get; set; }

    /// <summary>Fewer frames of a figure than this (all the dancers' together) are found one by one: the solvers to make cost more than the processors save.</summary>
    private const int FewFrames = 600;
    /// <summary>
    /// The frames (all the dancers' together) that are worth another processor, and the most processors used: measured
    /// on 24 processors, an edit of a two-minute duet took 73 ms on one, 58 on four, 57 on six, 61 on eight and 67 on
    /// sixteen (DESIGN.md 120.10: the solver allocates much, and more threads wait more for the collector).
    /// </summary>
    private const int FramesWorthAnother = 250, MostAtOnce = 6;

    /// <summary>
    /// Every dancer at every frame, for a long clip, found on several processors at once (DESIGN.md 120.10); null for a
    /// short one. What a figure is at a moment depends on the IR and the moment alone, not on which moments were
    /// asked before: the frames are cut into stretches of time, and each stretch is found by solvers of its own,
    /// built from the same IR (a solver keeps what it found, and is one thread's). The numbers are the same.
    /// </summary>
    private static Posed[][]? PosedAhead(MotionIr ir, Dictionary<string, FigureSolver> solvers, double beatsPerFrame, double[] beatOfFrame)
    {
        int frames = beatOfFrame.Length, dancers = ir.Dancers.Count;
        int stretch;
        if (FramesAtOnce is { } asked)
        {
            stretch = Math.Max(1, asked);
        }
        else
        {
            if (frames * dancers < FewFrames || Environment.ProcessorCount < 2)
                return null;
            int processors = Math.Min(Math.Min(Environment.ProcessorCount, MostAtOnce), Math.Max(2, frames * dancers / FramesWorthAnother));
            stretch = (frames + processors - 1) / processors;
        }
        int stretches = (frames + stretch - 1) / stretch;
        if (stretches <= 1 || dancers == 0)
            return null;

        var posed = new Posed[dancers][];
        for (int d = 0; d < dancers; d++)
            posed[d] = new Posed[frames];
        bool life = LifeOn, follow = FollowOn;
        try
        {
            Parallel.For(0, stretches, s =>
            {
                using var _ = Life(life);
                using var __ = Follow(follow);
                // The first stretch on the solvers the clip already has; the others on their own.
                var mine = s == 0 ? solvers : Solvers(ir, beatsPerFrame, beatOfFrame);
                int from = s * stretch, to = Math.Min(frames, from + stretch);
                for (int d = 0; d < dancers; d++)
                {
                    var solver = mine[ir.Dancers[d].Id];
                    var travel = ir.Inplace && ir.TotalBeats > 0 ? solver.Travel : default;
                    for (int f = from; f < to; f++)
                        posed[d][f] = PoseFrame(solver, ir, beatOfFrame[f], travel);
                }
            });
        }
        catch (AggregateException failed) when (failed.InnerExceptions.Count > 0)
        {
            // As found one by one: what went wrong, not a list of it.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed.InnerExceptions[0]).Throw();
        }
        return posed;
    }

    public static MotionClip Solve(MotionIr ir, List<Diagnostic> diagnostics)
    {
        int fps = ir.Fps;
        var clip = Head(ir);

        // Frames are even in seconds; where the tempo changes, the beats between two of them change.
        double totalSeconds = clip.SecondsAt(ir.TotalBeats);
        int frames = (int)Math.Ceiling(totalSeconds * fps - 1e-9) + 1;
        var beatOfFrame = new double[frames];
        for (int f = 0; f < frames; f++)
            beatOfFrame[f] = clip.BeatOfFrame(f);
        // The solver's own small step of time, for smoothing: a frame at the first tempo.
        double beatsPerFrame = ir.Tempo / (60.0 * fps);

        var solvers = Solvers(ir, beatsPerFrame, beatOfFrame);
        // A long clip's frames, found on every processor at once (DESIGN.md 120.10); null for a short one, found below one by one.
        var ahead = PosedAhead(ir, solvers, beatsPerFrame, beatOfFrame);

        // Head, chest and pelvis of every dancer at every frame, where they really are (before `inPlace`).
        var bodies = new Dictionary<string, List<Body>>();
        var unreached = new HashSet<int>();

        for (int d = 0; d < ir.Dancers.Count; d++)
        {
            var dancer = ir.Dancers[d];
            var solver = solvers[dancer.Id];
            var clipFigure = new ClipFigure { Id = dancer.Id, Name = dancer.Name, Model = dancer.Model, ModelHeight = dancer.ModelHeight };
            // The mouth sings with the song, on its clock: frames are even in seconds.
            var secondsOfFrame = Enumerable.Range(0, frames).Select(f => (double)f / fps).ToList();
            if (dancer.Sings is { } sung)
                clipFigure.Mouth = Mouth.Frames(sung, secondsOfFrame, clip.SecondsAt);
            // The face (DESIGN.md 131): its row's looks, and the eyes blinking by themselves as the rest of a body at rest moves.
            clipFigure.Face = Face.Frames(dancer.Tracks.GetValueOrDefault(Channels.Face), secondsOfFrame, clip.SecondsAt, dancer.Id, LifeOn && ir.Life > 0, totalSeconds, ir.Loop);
            // The eyes, where the neck does not turn as far as the head is sent (DESIGN.md 149): for a character, which has eyes.
            if (dancer.Model is not null)
            {
                var eyes = beatOfFrame.Select(b => (float)Math.Round(solver.EyesAside(b), 1)).ToList();
                clipFigure.Eyes = eyes.Any(e => e != 0) ? eyes : null;
            }
            // A mic in a hand (DESIGN.md 117): how far it is up at the mouth, for the preview to draw it.
            if (dancer.Mic is { } micHand)
                clipFigure.Mic = new ClipMic(micHand, beatOfFrame.Select(b => (float)Math.Round(solver.MicUp(b), 3)).ToList());
            // The hands at places of the dancer's own body (DESIGN.md 122), for the preview to put a character's there.
            clipFigure.Touch = solver.Touches(beatOfFrame);
            // The hands in another dancer's (DESIGN.md 134), for the preview to bring two characters' together.
            clipFigure.Join = solver.Joins(beatOfFrame);
            // A word of a move is told of at that word, once, with the beats it comes at (DESIGN.md 123.5).
            var moves = new InMoves(ir.Dancers.Count > 1 ? dancer.Id : null);
            foreach (var (seg, channel) in solver.MicHidden())
                moves.Say(diagnostics, "SH2018", DiagnosticSeverity.Warning, seg,
                    $"The mic is at the mouth here ({dancer.Id} is singing), and the hand that holds it wins: this word of the {channel} row is not seen. Move it to where {dancer.Id} does not sing, or give it to the other arm{(dancer.Mic == "both" ? " (with mic both, both hands are on the mic while singing; mic right frees the left)" : "")}.");
            if (solver.Juggling is { } juggle)
                JuggleProblems(dancer, juggle, clip, diagnostics, solver);
            var flagged = new HashSet<(Seg, string)>();
            Vec3[]? previous = null;
            double previousFacing = 0;
            var body = bodies[dancer.Id] = [];

            // A hand sent to a place on another dancer that is farther away than the arm is long.
            foreach (var (channel, side) in new[] { (Channels.LeftArm, 1), (Channels.RightArm, -1) })
            {
                if (!dancer.Tracks.TryGetValue(channel, out var arm))
                    continue;
                foreach (var seg in arm)
                {
                    // Taken over before it arrives: it was never going to get there.
                    if (seg.Kind != SegKinds.Reach || arm.Any(s => s.T0 > seg.T0 + 1e-9 && s.T0 < seg.T1 - 1e-9))
                        continue;
                    double shortfall = solver.ReachShortfall(seg, side);
                    if (shortfall > 0.03 && unreached.Add(seg.Src))
                        moves.Say(diagnostics, "SH2006", DiagnosticSeverity.Warning, seg, FormattableString.Invariant(
                            $"The hand does not get there: {(seg.Neighbor ? $"the neighbour's ({solver.Aim(seg, side).Other?.DancerId})" : seg.Target + "'s")} {seg.Part} is about {shortfall:0.00} m farther than the arm reaches. {(seg.Neighbor ? "Stand the two closer together (`at`, a `formation`: hand in hand is up to about a metre apart), or step toward it first." : "Start the two closer together (`at`), step toward it first, or lean (`torso`).")}"));
                }
            }

            if (solver.LoopProblem is { } problem && ir.Sections.Count > 0)
                diagnostics.Add(new Diagnostic("SH2005", DiagnosticSeverity.Warning, new TextSpan(ir.Sections[0].Src, "section".Length), problem));
            // What the feet were asked to do that the way they stood does not allow (a hop from both feet).
            foreach (var (seg, code, message) in solver.SupportProblems)
                if (flagged.Add((seg, code)))
                    moves.Say(diagnostics, code, code is "SH2016" or "SH2026" ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error, seg, message);
            // A foot the steps put down and its leg's row holds up: the leg row wins, and the foot stays in the air.
            foreach (var (seg, leg, at) in solver.FeetHeldUp())
                if (flagged.Add((seg, "SH2013")))
                    moves.Say(diagnostics, "SH2013", DiagnosticSeverity.Warning, seg, FormattableString.Invariant(
                        $"This puts the {(leg == Channels.LeftLeg ? "left" : "right")} foot on the floor at beat {at:0.##}, but the {leg} row still holds that leg up, and a leg's own row wins: the foot stays in the air. Put the leg down in its row by then (`down`, beside the other foot), or let it go to the steps (`skip`, landing where they put it){(seg.Kind == SegKinds.Jump ? ": the leg a jump lands on, shaped in the air, needs it" : "")}."));

            // A foot moved while the body sits: the seat is where the feet are, so it would slide with them.
            // (Said once for a dancer, at the first such word: the others are the same mistake.)
            if (solver.MovedSeated().OrderBy(s => s.T1).FirstOrDefault() is { } seated && flagged.Add((seated, "SH2024")))
                moves.Say(diagnostics, "SH2024", DiagnosticSeverity.Warning, seated,
                        "The feet move here while the body is on a seat, or on its way down to it or up from it (`sit` in the height row), and the seat is measured from the feet: it would slide with them. A height moves through ALL of the word before it, so hold it until the feet stand, and stand up before they go: `steps { leftFoot.fwd rightFoot.fwd stand:1 then:9 leftFoot.fwd }` with `height { mid:2 then:2 sit(0.45m):4 then:2 mid:2 }` walks, sits down over beats 2 to 4, sits, and is up over beats 8 to 10 for the step at 12.");
            // `inPlace`: the even part of the travel is taken out and handed to the engine as a velocity.
            clipFigure.Facing = [solver.FacingAt(0), solver.FacingAt(ir.TotalBeats)];
            var travel = ir.Inplace && ir.TotalBeats > 0 ? solver.Travel : default;
            if (ir.Inplace && ir.TotalBeats > 0)
            {
                double seconds = totalSeconds;
                clipFigure.Velocity = [Math.Round(travel.X / seconds, 4), Math.Round(travel.Z / seconds, 4)];
            }

            void Flag(string channel, double t, string code, DiagnosticSeverity severity, string message, bool evenIfFree = false)
            {
                // A knee bend is written in the same row as the steps: what the feet cannot do may be its doing.
                var seg = SegAt(dancer, channel, t) ?? (channel == Channels.Support ? SegAt(dancer, Channels.Height, t) : null);
                // A sharp word goes in the same seconds at any tempo: more time is not what helps it.
                if (code == "SH2003" && seg is { Ease: "sharp" })
                    message = message.Replace("Give it more time, or lower the tempo.",
                        "A @sharp word goes in 0.15 s at any tempo: write a target nearer to it before it, or take the @sharp off.");
                if (seg is not null && (evenIfFree || !seg.Free) && flagged.Add((seg, code)))
                    moves.Say(diagnostics, code, severity, seg, message);
            }

            for (int f = 0; f < frames; f++)
            {
                double t = beatOfFrame[f];
                var posed = ahead is null ? PoseFrame(solver, ir, t, travel) : ahead[d][f];
                var (problems, facing) = (posed.Problems, posed.Facing);
                // What is too fast is judged on the words, not on what Shosa adds to them (DESIGN.md 153).
                var pose = posed.Written;
                body.Add(posed.Body);
                clipFigure.Frames.Add(posed.Data);
                clipFigure.Yaws.Add(facing);
                clipFigure.Rotations.Add(posed.Turns);
                if (posed.Hands is { } fingers)
                    (clipFigure.Hands ??= []).Add(fingers);

                if (problems.Overreach)
                    Flag(Channels.Support, t, "SH2002", DiagnosticSeverity.Warning,
                        "The foot is put farther away than the leg is long. Make the step smaller, or bend the knees (a low level).", evenIfFree: true);
                if (problems.HandShort is { } arm)
                    Flag(arm, t, "SH2015", DiagnosticSeverity.Warning,
                        "The hand stays where it was in the room (`stay`), and the arm does not reach it here: the body has moved too far from it. Lean or sink less while it stays, or let the hand go (a word after `stay`).");
                if (problems.BothFeetOff is { } leg)
                    Flag(leg, t, "SH2004", DiagnosticSeverity.Error,
                        "This leg leaves the floor while the other one is not carrying the weight. Step onto the other foot first.");
                if (problems.ShouldersShort is { } shoulders)
                {
                    static string Side(double degrees) => FormattableString.Invariant($"{Math.Abs(degrees):0.#}° {(degrees >= 0 ? "left" : "right")}");
                    // Without a word of their own the shoulders are square to the feet: it is the hips that turned them away.
                    string row = SegAt(dancer, Channels.Shoulders, t) is null ? Channels.Hips : Channels.Shoulders;
                    // Said of where the word arrives (on the way the numbers are between two words), if it is short there too.
                    if (SegAt(dancer, row, t) is { } word && solver.ShouldersShortAt(word.T1) is { } arrived)
                        shoulders = arrived;
                    bool leaning = shoulders.Lean >= 5;
                    string lean = leaning ? FormattableString.Invariant($", and over a lean of {shoulders.Lean:0}° a turn of the chest shows less from above") : "";
                    string wanted = Math.Abs(shoulders.Wanted) < 0.05 ? "square to the feet" : $"{Side(shoulders.Wanted)} of the feet";
                    string stand = leaning ? ", stand up more" : "";
                    // Bent nearly level, a turn about the spine hardly shows from above (at level, not at
                    // all): what turns the shoulders there is the way the bend points (writing trial 18).
                    string way = shoulders.Wanted >= 0 ? "left" : "right";
                    string help = row == Channels.Shoulders && shoulders.Lean >= 75
                        ? FormattableString.Invariant($"Bent this far, a turn about the spine hardly shows from above: bend toward that side instead (`torso {{ fwd.{way}({Math.Abs(shoulders.Wanted):0.#}) }}`), the hips further that way, or stand up more.")
                        : row == Channels.Shoulders
                        ? $"Turn the hips further that way{stand}, or write what they reach."
                        : $"With no `shoulders` row they stay square to the feet over these hips: turn them with the hips (`shoulders {{ {(shoulders.Reached >= 0 ? "left" : "right")}(20) }}`){stand}, or turn the hips less.";
                    Flag(row, t, "SH2010", DiagnosticSeverity.Warning, FormattableString.Invariant(
                        $"The shoulders {(Math.Abs(shoulders.Reached) < 0.05 ? "stay square to the feet" : $"get to {Side(shoulders.Reached)} of the feet")} here, not {wanted}: the chest turns at most {Vocabulary.MaxChestTurn:0}° on the hips{lean}. {help}"));
                }

                if (previous is not null)
                {
                    Speed(Rig.LHand, Channels.LeftArm, MaxHandSpeed, "hand");
                    Speed(Rig.RHand, Channels.RightArm, MaxHandSpeed, "hand");
                    // A foot moves because of a leg gesture if one is going on, else because of a step.
                    Speed(Rig.LAnkle, SegAt(dancer, Channels.LeftLeg, t) is null ? Channels.Support : Channels.LeftLeg, MaxFootSpeed, "foot");
                    Speed(Rig.RAnkle, SegAt(dancer, Channels.RightLeg, t) is null ? Channels.Support : Channels.RightLeg, MaxFootSpeed, "foot");
                }
                previous = pose;
                previousFacing = facing;

                void Speed(int joint, string channel, double limit, string what)
                {
                    // A hand is judged against the body it hangs on: an arm held out through a turn or
                    // a jump is not a fast arm. (The feet, which make the turn, are judged against the floor.)
                    // (Off the feet the feet are carried too: a headspin's are not fast feet. DESIGN.md 128.)
                    double speed = what == "hand" || solver.OffTheFeetAt(t)
                        ? (InBody(pose, joint, facing) - InBody(previous!, joint, previousFacing)).Length * fps
                        : (pose[joint] - previous![joint]).Length * fps;
                    // (A foot the whole body swings over — a cartwheel's, a kick up to the hands — goes faster than one a leg kicks.)
                    if (speed > (what == "foot" && solver.OffTheFeetAt(t) ? limit * OffFeetFaster : limit))
                        Flag(channel, t, "SH2003", DiagnosticSeverity.Warning,
                            $"Too fast to perform: the {what} would move at about {speed:0} m/s. Give it more time, or lower the tempo.");
                }
            }

            // The balls (DESIGN.md 118): drawn from the hands as they are, at the throw and at the catch.
            if (solver.Juggling is { } juggling)
                clipFigure.Juggle = JuggleFrames(juggling, clipFigure.Frames, fps);
            moves.Finish(diagnostics);
            clip.Figures.Add(clipFigure);
        }

        Spans(ir, clip);
        Collisions(ir, bodies, beatOfFrame, diagnostics);
        return clip;
    }

    /// <summary>A throw higher than this over the hand is a warning (SH2020): a 7 at a lively tempo is 2.5 m.</summary>
    private const double HighestThrow = 3.0;
    /// <summary>Seconds from one throw to the next below which the hands cannot keep up (SH2020).</summary>
    private const double QuickestBeat = 0.12;
    /// <summary>Metres a ring has to rise over the hands not to meet the others in the air (SH2020): they are 32 cm across.</summary>
    private const double LowestRing = 0.6;
    /// <summary>A juggling ring across, metres: a flat band 3.4 cm wide and 3.5 mm thick (the user).</summary>
    private const double RingAcross = 0.324;
    /// <summary>Metres a club has to rise over the hands to turn once clear of the others (SH2020): it is half a metre long.</summary>
    private const double LowestClub = 0.45;

    /// <summary>A juggle word's `every`, times a factor, as it is written: 1/2, 1, 3/2.</summary>
    private static string Every(Seg seg, double times)
    {
        double beats = (seg.Every ?? 0.5) * times;
        foreach (int d in new[] { 1, 2, 3, 4, 8 })
            if (Math.Abs(beats * d - Math.Round(beats * d)) < 1e-6)
                return d == 1 ? $"{Math.Round(beats)}" : $"{Math.Round(beats * d)}/{d}";
        return beats.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>What the juggle row asks that cannot be done or can hardly be, and the arm words it hides.</summary>
    /// <summary>Juggling.ClawCarry, as the warning says it.</summary>
    private const string ClawCarryText = "0.12";

    private static void JuggleProblems(DancerIr dancer, Juggling juggling, MotionClip clip, List<Diagnostic> diagnostics, FigureSolver solver)
    {
        var said = new HashSet<(int, string)>();
        void Say(Seg seg, string code, DiagnosticSeverity severity, string message)
        {
            if (said.Add((seg.Src, code)))
                diagnostics.Add(new Diagnostic(code, severity, new TextSpan(seg.Src, seg.Len), message));
        }
        foreach (var problem in juggling.Problems)
            Say(problem.Seg, problem.Code, problem.IsError ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning, problem.Message);

        var segs = dancer.Tracks[Channels.Juggle];
        foreach (var seg in segs)
        {
            double from = clip.SecondsAt(seg.T0), to = clip.SecondsAt(seg.T1);
            double beat = clip.SecondsAt(seg.T0 + (seg.Every ?? 0.5)) - from;
            if (beat < QuickestBeat)
                Say(seg, "SH2020", DiagnosticSeverity.Warning, FormattableString.Invariant(
                    $"A throw every {beat:0.00} s: the hands cannot keep up (each one throws and catches every {2 * beat:0.00} s; quick jugglers take 0.25 s or more). Throw less often (every 1/2 rather than 1/4), or lower the tempo."));
            var high = juggling.Rises().Where(r => r.Thrown >= from - 1e-6 && r.Thrown < to - 1e-6).Select(r => r.Rise).DefaultIfEmpty(0).Max();
            // Rings are 32.4 cm across: thrown lower than this they meet in the air and fall (the user). Higher is longer in the
            // air, which is a throw less often: the beats decide, not the hands.
            var low = juggling.Flights.Where(fl => fl.Value >= 3 && fl.Thrown >= from - 1e-6 && fl.Thrown < to - 1e-6)
                .Select(fl => 9.81 * Math.Pow(fl.Caught - fl.Thrown, 2) / 8).DefaultIfEmpty(double.PositiveInfinity).Min();
            if (juggling.Prop == "clubs" && low < LowestClub)
                Say(seg, "SH2020", DiagnosticSeverity.Warning, FormattableString.Invariant(
                    $"Clubs thrown {low:0.00} m high meet in the air: they are half a metre long and turn once on the way, and want {LowestClub:0.00} m or more. A throw goes higher for longer in the air, which is less often: every {Every(seg, 1.5)} rather than every {Every(seg, 1)}, or a slower tempo."));
            if (juggling.Prop == "rings" && low < LowestRing)
                Say(seg, "SH2020", DiagnosticSeverity.Warning, FormattableString.Invariant(
                    $"Rings thrown {low:0.00} m high meet in the air and fall: they are {RingAcross:0.000} m across, and want {LowestRing:0.0} m or more. A throw goes higher for longer in the air, which is less often: every {Every(seg, 2)} rather than every {Every(seg, 1)}, or a slower tempo."));
            if (high > HighestThrow)
                Say(seg, "SH2020", DiagnosticSeverity.Warning, FormattableString.Invariant(
                    $"The highest throw here goes {high:0.0} m above the hand: few can throw that high and catch it. Throw more often (every 1/4), raise the tempo, or use lower numbers."));
        }

        // Tricks the body has to make room for (DESIGN.md 118.12): under the leg, the leg lifted; behind the back, over the shoulder.
        // How high a ball thrown or caught behind the back has to rise to go past the shoulder, metres (SH2022).
        const double BackClear = 0.55;
        foreach (var flight in juggling.Flights.Where(f => f.Trick is not null && f.Seg is not null))
        {
            double beat = TempoMap.Beat(clip.Tempos, flight.Thrown);
            var pose = solver.Pose(beat, out _);
            string side = flight.From == 0 ? "right" : "left";
            if (flight.Trick == "underThrow")
            {
                var hip = pose[flight.From == 0 ? Rig.RHip : Rig.LHip];
                var knee = pose[flight.From == 0 ? Rig.RKnee : Rig.LKnee];
                if (knee.Y < hip.Y - 0.2)
                    Say(flight.Seg!, "SH2022", DiagnosticSeverity.Warning, FormattableString.Invariant(
                        $"The {side} hand throws from under the {side} leg at beat {beat:0.##}, and the leg is not lifted there: lift it in its row by then (`{side}Leg {{ fwd.bent }}`, the thigh level, the knee at the height of the hip), or the hand goes through the thigh."));
            }
            else if (flight.Trick == "backThrow")
            {
                double rise = 9.81 * Math.Pow(flight.Caught - flight.Thrown, 2) / 8;
                if (rise < BackClear)
                    Say(flight.Seg!, "SH2022", DiagnosticSeverity.Warning, FormattableString.Invariant(
                        $"Thrown from behind the back, it rises {rise:0.00} m: it has to clear the other shoulder, some {BackClear:0.00} m above the hand there. Throw a higher number (a 5), or less often."));
            }
        }
        // Caught behind the back (DESIGN.md 118.39): the ball comes down over the shoulder, so it has to go up past it.
        foreach (var flight in juggling.Flights.Where(f => f.BackCatch is not null))
        {
            double rise = 9.81 * Math.Pow(flight.Caught - flight.Thrown, 2) / 8;
            if (rise < BackClear)
                Say(flight.BackCatch!, "SH2022", DiagnosticSeverity.Warning, FormattableString.Invariant(
                    $"Caught behind the back at beat {TempoMap.Beat(clip.Tempos, flight.Caught):0.##}, it rises {rise:0.00} m: it has to come down over the shoulder, some {BackClear:0.00} m above the hand behind the back. Throw it higher (a 5), or less often."));
        }

        // A penguin's balls go up above the shoulders (the user): thrown in front of the belly and caught low behind the hip,
        // a ball has to be long in the air for it, which is a throw less often. Said once at each penguin word, of the balls
        // thrown in it (one thrown into it from a word before is thrown at that word's pace).
        foreach (var flight in juggling.PenguinFlights)
        {
            double caughtBeat = TempoMap.Beat(clip.Tempos, flight.Caught);
            if (flight.Seg is not { } word || word.Tricks?.Contains("penguinCatch") != true)
                continue;
            int hand = flight.From == 0 ? Rig.RHand : Rig.LHand, to = flight.To == 0 ? Rig.RHand : Rig.LHand;
            var atThrow = solver.Pose(TempoMap.Beat(clip.Tempos, flight.Thrown), out _);
            var atCatch = solver.Pose(caughtBeat, out _);
            double air = flight.Caught - flight.Thrown, y0 = atThrow[hand].Y, y1 = atCatch[to].Y;
            double up = (y1 - y0) / air + 9.81 * air / 2;
            double top = y0 + (up > 0 ? up * up / (2 * 9.81) : 0);
            double shoulders = Math.Max(atThrow[Rig.LShoulder].Y, atThrow[Rig.RShoulder].Y);
            if (top < shoulders)
                Say(word, "SH2020", DiagnosticSeverity.Warning, FormattableString.Invariant(
                    $"A penguin's ball goes up to {top:0.00} m here, below the shoulders ({shoulders:0.00} m): caught low behind the hip and thrown in front, it wants to go above them, and so to be longer in the air, which is a throw less often: every {Every(word, 2)} rather than every {Every(word, 1)}, or a slower tempo."));
        }

        // A claw catch too slow to be on the ball's way up (the user: snatched at the face before its top; at a quicker tempo).
        foreach (var (seg, air, most, reach, slowest, quickest, tooQuick) in juggling.ClawTiming)
        {
            double bpm = 60 / Math.Max(1e-6, clip.SecondsAt(seg.T0 + 1) - clip.SecondsAt(seg.T0));
            double low = Math.Ceiling(bpm * slowest), high = Math.Floor(bpm * quickest);
            string range = low <= high
                ? FormattableString.Invariant($"It suits a tempo of about {low:0} to {high:0} (it is {bpm:0}).")
                : "No tempo suits it with these throws.";
            string what = tooQuick
                ? FormattableString.Invariant($"Clawed at the face, the catching hand has not the time to come up there ({reach:0.00} s after its own throw) and bring the ball down again ({ClawCarryText} s) before it throws it: it is hurried.")
                : FormattableString.Invariant($"Clawed at the face near its top, a ball has to get there within {most:0.00} s of the throw; here the catching hand is up at the face only {air:0.00} s after it (its own throw comes first, then {reach:0.00} s to come up), so the ball has fallen well past its top.");
            Say(seg, "SH2023", DiagnosticSeverity.Warning, what + " " + range);
        }

        // An arm's word that arrives while the juggling has the arms is not seen.
        foreach (var channel in new[] { Channels.LeftArm, Channels.RightArm })
        {
            if (!dancer.Tracks.TryGetValue(channel, out var arm))
                continue;
            foreach (var seg in arm.Where(s => s.Kind is not (SegKinds.Hold or SegKinds.Stay)))
            {
                if (juggling.Busy.Any(b => seg.At > b.From + 1e-6 && seg.At < b.To - 1e-6))
                    Say(seg, "SH2021", DiagnosticSeverity.Warning,
                        $"{dancer.Id} is juggling here, and the juggle row has both arms: this word of the {channel} row is not seen. Move it to where the juggle row has no pattern (`skip` there), or juggle later.");
            }
        }
    }

    /// <summary>
    /// The balls at each frame, for the preview: where each one is (x y z), the hand it left and the one it
    /// goes to (0 right, 1 left; the same while held), how far through its flight (0..1), and a club's turn.
    /// </summary>
    private static ClipJuggle JuggleFrames(Juggling juggling, List<float[]> frames, int fps)
    {
        Vec3 Joint(int frame, int joint)
        {
            var f = frames[Math.Clamp(frame, 0, frames.Count - 1)];
            return new Vec3(f[joint * 3], f[joint * 3 + 1], f[joint * 3 + 2]);
        }
        // A ball lies in the hand toward the fingers, so they can close on it: past the wrist along the forearm, and on top
        // of the hand (the user: at 5 cm it was too near the body to be held). A ring is gripped in the fist, nearer.
        double along = juggling.Prop == "rings" ? 0.05 : 0.085;
        Vec3 Palm(int hand, double sec)
        {
            double at = sec * fps;
            int f = (int)Math.Floor(at);
            double u = at - f;
            int wrist = hand == 0 ? Rig.RHand : Rig.LHand, elbow = wrist - 1;
            var w = Vec3.Lerp(Joint(f, wrist), Joint(f + 1, wrist), u);
            var e = Vec3.Lerp(Joint(f, elbow), Joint(f + 1, elbow), u);
            // A claw holds it under the palm, turned down (DESIGN.md 118.12). A penguin's palm is up again, the wrist bent in
            // and the fingers out (118.18): as the others', so the preview, which puts the ball on the character's own palm
            // and adds only how far this is from that, does not push it behind the hand.
            var style = juggling.StyleAt(hand, sec);
            // Turned out (takeouts' swipe), the ball is beside the palm, which the preview finds on the hand itself.
            double up = style == Juggling.Style.Claw ? -0.05 : style == Juggling.Style.Outward ? 0 : 0.04;
            return w + (w - e).Normalized() * along + Vec3.Up * up;
        }
        int Stacked(int ball, double sec)
        {
            int hand = juggling.HandOf(ball, sec), below = 0;
            for (int b = 0; b < ball; b++)
                if (juggling.HandOf(b, sec) == hand)
                    below++;
            return below;
        }

        var result = new ClipJuggle(juggling.Prop, juggling.Balls, [], [],
            [.. juggling.Flights.Select(fl => new[] { fl.Ball, fl.From, fl.To, (float)Math.Round(fl.Thrown, 4), (float)Math.Round(fl.Caught, 4), fl.Mills ? 1f : 0f, fl.MillsThird })], [], [], [], [], [], []);
        for (int f = 0; f < frames.Count; f++)
        {
            double sec = (double)f / fps;
            var data = new float[juggling.Balls * 7];
            for (int b = 0; b < juggling.Balls; b++)
            {
                var (at, from, to, u, spin) = juggling.Ball(b, sec, Palm, Stacked);
                data[b * 7] = (float)Math.Round(at.X, 4);
                data[b * 7 + 1] = (float)Math.Round(at.Y, 4);
                data[b * 7 + 2] = (float)Math.Round(at.Z, 4);
                data[b * 7 + 3] = from;
                data[b * 7 + 4] = to;
                data[b * 7 + 5] = (float)Math.Round(u, 3);
                data[b * 7 + 6] = (float)Math.Round(spin, 3);
            }
            result.Frames.Add(data);
            result.Weight.Add((float)Math.Round(juggling.Weight(sec), 3));
            result.Styles.Add([(int)juggling.StyleAt(0, sec), (int)juggling.StyleAt(1, sec)]);
            result.Mills.Add((float)Math.Round(juggling.MillsAt(sec) * juggling.Weight(sec), 3));
            result.Follow!.Add((float)Math.Round(juggling.TakeoutAt(sec) * juggling.Weight(sec), 3));
            result.Plane!.Add([(float)Math.Round(juggling.RoundPlane(0, sec) * juggling.Weight(sec), 3), (float)Math.Round(juggling.RoundPlane(1, sec) * juggling.Weight(sec), 3)]);
            // How much the windmill's top arm has its forearm drawn in, [right, left]: the preview, which solves a
            // character's arms again in Mills' Mess and the windmill, lets its hand in to the trunk as much (DESIGN.md 118.33).
            result.Pull!.Add([(float)Math.Round(juggling.WindmillPull(0, sec) * juggling.Weight(sec), 3), (float)Math.Round(juggling.WindmillPull(1, sec) * juggling.Weight(sec), 3)]);
            // How much the windmill's hand from under the arm goes round its wheel, its elbow held, [right, left]: the preview
            // keeps a character's elbow where the figure's is, scaled, as much (DESIGN.md 118.34).
            float HeldWheel(int hand) => juggling.Wheel(hand, sec) is { Held: true } w ? (float)Math.Round(w.Weight * juggling.Weight(sec), 3) : 0f;
            result.Wheel!.Add([HeldWheel(0), HeldWheel(1)]);
        }
        return result;
    }

    private const double HeadRadius = 0.10, TrunkRadius = 0.11, LegRadius = 0.05, StandingAnkle = 0.15;

    /// <summary>Where a dancer's head, trunk and legs (hip, knee, ankle) really are at a frame.</summary>
    private readonly record struct Body(Vec3 Head, Vec3 Chest, Vec3 Waist, Vec3 Pelvis, Vec3[] Left, Vec3[] Right);

    /// <summary>From a line segment to a dancer's spine, which is two: pelvis to waist, waist to chest.</summary>
    private static double TrunkGap(Vec3 a0, Vec3 a1, Body body) =>
        Math.Min(Between(a0, a1, body.Pelvis, body.Waist), Between(a0, a1, body.Waist, body.Chest));

    /// <summary>How far the legs two dancers stand on are from each other (less than nothing: one is through the other).</summary>
    private static double LegGap(Body p, Body q)
    {
        double gap = double.PositiveInfinity;
        for (int a = 0; a < 2; a++)
        {
            var mine = a == 0 ? p.Left : p.Right;
            for (int b = 0; b < 2; b++)
            {
                var theirs = b == 0 ? q.Left : q.Right;
                if (mine[2].Y > StandingAnkle || theirs[2].Y > StandingAnkle)
                    continue;
                for (int i = 0; i < 2; i++)
                {
                    for (int j = 0; j < 2; j++)
                        gap = Math.Min(gap, Between(mine[i], mine[i + 1], theirs[j], theirs[j + 1]) - 2 * LegRadius);
                }
            }
        }
        return gap;
    }

    /// <summary>
    /// SH2007. Two dancers in the same place: a head or a trunk inside another's, or a leg one
    /// stands on through a leg the other stands on (two who bend their knees too near each
    /// other: the 10th writing trial). Arms and a leg in the air are left out — hands are meant
    /// to meet, and a kick that lands is the point of it. Said once for each pair, at the first moment.
    /// </summary>
    private static void Collisions(MotionIr ir, Dictionary<string, List<Body>> bodies, double[] beatOfFrame, List<Diagnostic> diagnostics)
    {
        for (int i = 0; i < ir.Dancers.Count; i++)
        {
            for (int j = i + 1; j < ir.Dancers.Count; j++)
            {
                DancerIr a = ir.Dancers[i], b = ir.Dancers[j];
                var framesA = bodies[a.Id];
                var framesB = bodies[b.Id];
                for (int f = 0; f < framesA.Count; f++)
                {
                    var (p, q) = (framesA[f], framesB[f]);
                    // The nearest of five pairs, the first of them when two are as near. (Named only when they meet:
                    // at every frame of every pair of dancers, the names were most of what a clip of two left behind.)
                    Span<double> gaps =
                    [
                        (p.Head - q.Head).Length - 2 * HeadRadius,
                        TrunkGap(p.Head, p.Head, q) - HeadRadius - TrunkRadius,
                        TrunkGap(q.Head, q.Head, p) - HeadRadius - TrunkRadius,
                        Math.Min(TrunkGap(p.Pelvis, p.Waist, q), TrunkGap(p.Waist, p.Chest, q)) - 2 * TrunkRadius,
                        LegGap(p, q),
                    ];
                    int nearest = 0;
                    for (int k = 1; k < gaps.Length; k++)
                    {
                        if (gaps[k] < gaps[nearest])
                            nearest = k;
                    }
                    if (gaps[nearest] >= 0)
                        continue;
                    (double Gap, string What) worst = (gaps[nearest], nearest switch
                    {
                        0 => "heads",
                        1 => $"{a.Id}'s head and {b.Id}'s body",
                        2 => $"{b.Id}'s head and {a.Id}'s body",
                        3 => "bodies",
                        _ => "legs",
                    });

                    double t = beatOfFrame[f];
                    var span = new[] { Channels.Torso, Channels.Support, Channels.Height }
                        .SelectMany(channel => new[] { SegAt(a, channel, t), SegAt(b, channel, t) })
                        .Where(seg => seg is not null && seg.Kind != SegKinds.Hold)
                        .Select(seg => new TextSpan(seg!.Src, seg.Len))
                        .FirstOrDefault(ir.Sections.LastOrDefault(s => s.T0 <= t) is { } section ? new TextSpan(section.Src, "section".Length) : default);
                    string what = worst.What is "heads" or "bodies" or "legs" ?$"the {worst.What} of {a.Id} and {b.Id}" : worst.What;
                    diagnostics.Add(new Diagnostic("SH2007", DiagnosticSeverity.Warning, span, FormattableString.Invariant(
                        $"Two dancers are in the same place: at beat {t:0.##} {what} run into each other. Start them farther apart (`at`), or make the movement smaller.")));
                    break;
                }
            }
        }
    }

    /// <summary>The shortest distance between two line segments (either may be a point).</summary>
    private static double Between(Vec3 a0, Vec3 a1, Vec3 b0, Vec3 b1)
    {
        Vec3 u = a1 - a0, v = b1 - b0, w = a0 - b0;
        double uu = u.Dot(u), uv = u.Dot(v), vv = v.Dot(v), uw = u.Dot(w), vw = v.Dot(w);
        double det = uu * vv - uv * uv;
        double s = det > 1e-12 ? Math.Clamp((uv * vw - vv * uw) / det, 0, 1) : 0;
        double r = vv > 1e-12 ? Math.Clamp((uv * s + vw) / vv, 0, 1) : 0;
        s = uu > 1e-12 ? Math.Clamp((uv * r - uw) / uu, 0, 1) : 0;
        return (w + u * s - v * r).Length;
    }

    /// <summary>
    /// A joint as seen from the pelvis by a dancer facing <paramref name="yaw"/>: to its left, up, and forward.
    /// The facing is the feet's, not the line of the hips: a direction word of an arm is measured from the
    /// feet, so a hand held out stays where it is in the room while the hips whip round under it (`hips`).
    /// </summary>
    private static Vec3 InBody(Vec3[] pose, int joint, double yaw)
    {
        var d = pose[joint] - pose[Rig.Pelvis];
        return new Vec3(d.Dot(Vec3.Left(yaw)), d.Y, d.Dot(Vec3.Forward(yaw)));
    }

    private static Seg? SegAt(DancerIr dancer, string channel, double t)
    {
        if (!dancer.Tracks.TryGetValue(channel, out var segs))
            return null;
        // The last word that is going on then, one that is not a hold if there is one. (Asked at every frame.)
        Seg? any = null;
        for (int i = segs.Count - 1; i >= 0; i--)
        {
            var s = segs[i];
            if (!(s.T0 < t && t <= s.T1 + 1e-9))
                continue;
            if (s.Kind != SegKinds.Hold)
                return s;
            any ??= s;
        }
        return any;
    }
}

internal struct PoseProblems
{
    public bool Overreach;
    /// <summary>The channel of a leg gesture made while the other foot is not planted.</summary>
    public string? BothFeetOff;
    /// <summary>The shoulders do not get where their row says: degrees from the feet reached and wanted, and the lean.</summary>
    public (double Reached, double Wanted, double Lean)? ShouldersShort;
    /// <summary>The channel of an arm whose hand `stay` keeps in the room out of its reach.</summary>
    public string? HandShort;
    /// <summary>Not a problem: off the feet (DESIGN.md 128), which way is up for the hips, which are not level there; null on the feet.</summary>
    public Vec3? HipsUp;
}

/// <summary>Shape-preserving cubic through keys: no overshoot, and at rest wherever a value repeats.</summary>
internal sealed class Curve
{
    private readonly List<double> _t = [];
    private readonly List<double> _v = [];
    private double[]? _slopes;

    public void Add(double t, double v)
    {
        if (_t.Count > 0 && t <= _t[^1] + 1e-9)
        {
            _v[^1] = v;
        }
        else
        {
            _t.Add(t);
            _v.Add(v);
        }
        _slopes = null;
    }

    public double Eval(double t)
    {
        int n = _t.Count;
        if (n == 0)
            return 0;
        if (n == 1 || t <= _t[0])
            return _v[0];
        if (t >= _t[n - 1])
            return _v[n - 1];

        _slopes ??= Slopes();
        int i = 0;
        while (i < n - 2 && t > _t[i + 1])
            i++;

        double h = _t[i + 1] - _t[i], u = (t - _t[i]) / h, u2 = u * u, u3 = u2 * u;
        return (2 * u3 - 3 * u2 + 1) * _v[i] + (u3 - 2 * u2 + u) * h * _slopes[i]
            + (-2 * u3 + 3 * u2) * _v[i + 1] + (u3 - u2) * h * _slopes[i + 1];
    }

    private double[] Slopes()
    {
        int n = _t.Count;
        var slopes = new double[n];
        for (int i = 1; i < n - 1; i++)
        {
            double before = (_v[i] - _v[i - 1]) / (_t[i] - _t[i - 1]);
            double after = (_v[i + 1] - _v[i]) / (_t[i + 1] - _t[i]);
            slopes[i] = before * after <= 0 ? 0 : 2 * before * after / (before + after);
        }
        return slopes;
    }
}

internal sealed partial class FigureSolver
{
    private bool _toForehead, _fromForehead;   // while an arm is on its way to the forehead, or away from it (ArmBlend)

    private sealed class FootMove
    {
        public double T0, T1;
        public Vec3 From, To;
        public double YawFrom, YawTo;
        public double Lift;
        public bool Orbit;
        public Vec3 Pivot;
        public double Angle;
        public bool Air;
        public double AirHeight;
        /// <summary>
        /// How far the foot bows aside at the middle of its way and back. In the air, the feet of a
        /// changement pass each other apart; on the floor, a foot whose straight way would run through
        /// the standing foot goes round it (<see cref="GoRound"/>).
        /// </summary>
        public Vec3 Open;
        /// <summary>
        /// In the air of a jump that beats (`jump.beat`, DESIGN.md 127): how many times the legs close crossed before
        /// they land, and how far ahead of the middle of the two this foot is at the take-off and at the landing. At
        /// each beat it is as far ahead as it lands, or as far behind: the last beat the other way round from the
        /// landing, the one before as the landing, and so on.
        /// </summary>
        public int Beats;
        public Vec3 ForeFrom, ForeTo;
        /// <summary>How high the foot is held off the floor when the move begins and when it ends (a foot left in the air after a hop or a leap stays at LiftTo).</summary>
        public double LiftFrom, LiftTo;
        /// <summary>How much of a stride the step goes the way the foot points: 1 forward, -1 back, 0 sideways.</summary>
        public double Along;
        /// <summary>The word of the support track that made the move.</summary>
        public Seg? Seg;
    }

    /// <summary>Where the feet and the weight are between two events of the support track.</summary>
    private sealed class Stand
    {
        public Vec3 Left, Right, Weight;
        public double LeftYaw, RightYaw, Yaw, Float;
        /// <summary>How high each foot is held off the floor between moves: 0 on the floor, more after landing a hop or a leap on the other foot.</summary>
        public double LeftUp, RightUp;
        public char On = 'B';   // the supporting foot: L, R or Both
        /// <summary>A shift that did not get the weight over its foot (a wide stance): the other foot still carries some, and slides to close.</summary>
        public bool Short;
        /// <summary>The middle of the feet where the steps last put them (a pose's stance does not move it); null until a word of the steps has.</summary>
        public Vec3? Home;
        /// <summary>What carries the weight (DESIGN.md 128): the feet, or `hands`, `head`, `back`, `seat`, `knees` … on the floor at <see cref="BasePoint"/>.</summary>
        public string Base = Feet;
        public Vec3 BasePoint;
        public const string Feet = "feet";
        public Stand Clone() => (Stand)MemberwiseClone();
    }

    private struct CoreState
    {
        public double Yaw;
        public Vec3 Fwd, Left;
        public Vec3 LPos, RPos;
        public double LYaw, RYaw, LLift, RLift;
        public double LPitch, RPitch;   // the foot about its ankle, radians; positive lifts the toes
        /// <summary>How far each foot may rise onto its toes for its leg to reach, 0..1 of <see cref="RollMost"/>: a foot about to step, and on its way up.</summary>
        public double LRoll, RRoll;
        public bool LAir, RAir;
        public double GwL, GwR;     // how far each leg is into a gesture, 0..1
        public Vec3 TorsoUp;
        /// <summary>How far the back is rounded: 0 a straight spine, 1 the whole of `@round`.</summary>
        public double Round;
        /// <summary>Where the `shoulders` row puts the line of the shoulders on the floor: radians from the feet, positive to the left.</summary>
        public double Shoulders;
        /// <summary>How far the hips are turned over the feet about the vertical, radians, positive to the left; and their own left and forward.</summary>
        public double Hips;
        public Vec3 HipLeft, HipFwd;
        public Vec3 P;             // pelvis over the floor
        public double WantY, Deficit, CeilingY, Raise, Float;
        /// <summary>How far the height row stands below standing straight (soft knees, a plié).</summary>
        public double Drop;
        /// <summary>How far the body is on a seat (`sit(0.45m)`): 0 standing, 1 sitting; and how high that seat is, metres.</summary>
        public double Sit, Seat;
    }

    /// <summary>The spine and what hangs on it, before arms and legs.</summary>
    private struct Trunk
    {
        public CoreState C;
        /// <summary>Up, Left and Fwd are the chest's own: with a rounded back the chest leans further than the line from the pelvis to it.</summary>
        public Vec3 Pelvis, Waist, Chest, Head, Up, Left, Fwd;
        /// <summary>
        /// The chest's frame square to the feet: what the head is measured against. The hips and the
        /// shoulders turn under the head, so the face keeps looking where the head's own word says.
        /// </summary>
        public Vec3 FaceLeft, FaceFwd;
        /// <summary>
        /// When the chest would have to turn on the hips further than it can to put the shoulders where
        /// their row says: the degrees from the feet they reach instead, and the lean that takes the rest.
        /// </summary>
        public (double Reached, double Wanted, double Lean)? Short;
        public readonly Vec3 Shoulder(int side) => Chest + Left * (Rig.ShoulderHalf * side) - Up * Rig.ShoulderDrop;

        // ---- Off the feet (DESIGN.md 128). All nothing for a body on its feet.
        /// <summary>How far the weight is off the feet, 0..1; and how far the whole body is tipped as the torso's row says (on the hands, the head, the back), not standing on level hips.</summary>
        public double Off, Tipped;
        /// <summary>What carries the weight, from what, and how far it has gone over.</summary>
        public BaseSpan From, To;
        public double Share;
        /// <summary>The hips' own up: straight up on the feet, a seat and the knees; the spine's way when the body is tipped.</summary>
        public Vec3 PelvisUp;
        /// <summary>How far above the floor the shoulders are held on the hands (the arms straight, or bent as their rows say).</summary>
        public double Reach;
    }

    /// <summary>A share of the way from the middle to a foot at which the weight is over that foot, and the other may lift.</summary>
    private const double OverTheFoot = 0.8;

    private readonly DancerIr _dancer;
    public string DancerId => _dancer.Id;
    private readonly Func<string, FigureSolver?> _others;
    private readonly Func<IEnumerable<FigureSolver>> _everybody;
    /// <summary>Who each `neighbor` word found beside the dancer (null: nobody), found once, when the word arrives.</summary>
    private readonly Dictionary<Seg, FigureSolver?> _neighbors = [];
    private readonly IReadOnlyList<TempoIr> _tempos;
    private readonly double _dt, _length;
    private readonly bool _loop;
    private readonly Vec3 _origin;
    private double _yawStart, _leftYawStart, _rightYawStart;
    private Vec3 _leftStart, _rightStart;
    private readonly List<FootMove> _leftMoves = [], _rightMoves = [];
    private readonly Curve _weightX = new(), _weightZ = new(), _float = new();
    private double _weightTime, _floatTime;
    private readonly List<(double T0, double T1, double From, double To)> _turns = [];
    private readonly List<(double T0, double Up, double Land, double T1, double Height, double Bend, double Give)> _jumps = [];
    /// <summary>Sissonnes: the leg thrown out, when both feet leave the floor, and when the other lands (DESIGN.md 85.6).</summary>
    private readonly List<(bool Left, double Up, double Land)> _thrown = [];
    /// <summary>Where in the room each `stay` keeps its hand (found once), and the ones being found.</summary>
    private readonly Dictionary<Seg, Vec3> _stayHands = [];
    private readonly HashSet<Seg> _staying = [];
    private readonly List<Seg> _height, _leftArm, _rightArm, _leftLeg, _rightLeg, _turnout, _hips, _torso, _shoulders, _head;
    private bool _built;
    private int _posing;

    // A body nobody tells to move is not still (DESIGN.md 94): it breathes, its weight drifts from foot to
    // foot, the chest and the head go a little with the arms. Only rows the dancer has no words in, and
    // only as much as the feet stand still. No chance in it: the same text moves the same way, and a loop
    // joins (the periods divide it). Each dancer has its own phase, so a line does not breathe as one.
    private const double BreathSeconds = 3.6, SwaySeconds = 7.2;
    /// <summary>How much of a body's own small movements a row the dancer wrote has on top of its words (DESIGN.md 153).</summary>
    private const double WrittenLife = 0.6;
    /// <summary>A hand on the other shoulder (`shoulder.across`, DESIGN.md 154): the wrist this far below the top of the
    /// spine and ahead of it (metres), the right one this much further ahead, on top of the left.</summary>
    private const double AcrossShoulderBelow = 0.17, AcrossShoulderAhead = 0.13, AcrossShoulderOnTop = 0.05;
    private double _breath, _sway, _wander, _phase, _lifeShare = 1;
    private bool _alive;

    private void SetUpLife(double life)
    {
        // (`life 50%` makes all of it half as much; `life 0%` none: DESIGN.md 153.)
        _alive = Solver.LifeOn && life > 0;
        _lifeShare = _alive ? life : 0;
        double perSecond = TempoMap.BpmAt(_tempos, 0) / 60;
        double Period(double seconds)
        {
            double beats = seconds * perSecond;
            if (!_loop)
                return beats;
            int times = (int)Math.Round(_length / beats);
            if (times < 1)
            {
                // A loop shorter than half a breath: it would breathe at the loop's pace, so it does not sway at all.
                if (_length < beats * 0.5)
                    _lifeShare = 0;
                times = 1;
            }
            return _length / times;
        }
        _breath = Period(BreathSeconds);
        _sway = Period(SwaySeconds);
        _wander = Period(SwaySeconds * 1.5);
        uint hash = 2166136261;
        foreach (char ch in _dancer.Id)
            hash = (hash ^ ch) * 16777619;
        _phase = hash % 1000 / 1000.0;
    }

    private double Wave(double t, double period, double shift = 0) =>
        _lifeShare * Math.Sin(2 * Math.PI * (t / period + _phase + shift));

    /// <summary>How still the feet are around t: 0 while a foot moves, 1 from 0.8 s away from any move of either foot.</summary>
    private double FeetStill(double t)
    {
        double ramp = 0.8 * PerSecond(t), nearest = double.MaxValue;
        for (int side = 0; side < 2; side++)
        {
            foreach (var move in side == 0 ? _leftMoves : _rightMoves)
            {
                double d = t < move.T0 ? move.T0 - t : t > move.T1 ? t - move.T1 : 0;
                nearest = Math.Min(nearest, d);
            }
        }
        return nearest >= ramp ? 1 : Smooth(nearest / ramp);
    }

    /// <summary>How far an arm is raised, 0 hanging to 1 overhead, and how far it is held forward (0..1), as its row carries it.</summary>
    private static (double Up, double Fwd) ArmRaise(List<Seg> arm, double t) =>
        Chain(arm, t, seg => seg switch
        {
            null => (0.0, 0.0),
            { Dir: { } d } => ((d[1] + 1) / 2, Math.Max(0, d[2])),
            { Kind: SegKinds.Anchor, Anchor: "head" or "forehead" } => (0.85, 0.3),
            { Kind: SegKinds.Anchor } => (0.4, 0.5),
            _ => (0.5, 0.5),
        }, (a, b, e) => (a.Item1 + (b.Item1 - a.Item1) * e, a.Item2 + (b.Item2 - a.Item2) * e));

    public FigureSolver(DancerIr dancer, MotionIr ir, double beatsPerFrame, Func<string, FigureSolver?> others, Func<IEnumerable<FigureSolver>>? everybody = null)
    {
        _dancer = dancer;
        _others = others;
        _everybody = everybody ?? (() => []);
        _tempos = TempoMap.Of(ir.Tempos, ir.Tempo);
        _dt = beatsPerFrame;
        _length = ir.TotalBeats;
        _loop = ir.Loop && ir.TotalBeats > 0;
        _yawStart = dancer.FacingDeg * Math.PI / 180;
        _origin = new Vec3(dancer.X, 0, dancer.Z);

        _height = Row(Channels.Height);
        _leftArm = Row(Channels.LeftArm);
        _rightArm = Row(Channels.RightArm);
        _leftLeg = Row(Channels.LeftLeg);
        _rightLeg = Row(Channels.RightLeg);
        _turnout = Row(Channels.Turnout);
        _torso = Row(Channels.Torso);
        _shoulders = Row(Channels.Shoulders);
        _hips = Row(Channels.Hips);
        _head = Row(Channels.Head);
        _leftHand = Row(Channels.LeftHand);
        _rightHand = Row(Channels.RightHand);
        _sits = _height.Any(seg => seg.Seat is not null);
        SetUpLife(ir.Life);
        SetUpMic();
        SetUpFollow(ir);
        Juggling = Juggling.Build(dancer, _tempos);
    }

    /// <summary>The juggle row timed (DESIGN.md 118), or null for a dancer that does not juggle.</summary>
    public Juggling? Juggling { get; }

    // ---- The hands (DESIGN.md 126): the fingers, and how the hand is turned on its wrist. A row of their own beside
    // the arms: nothing of the body's pose depends on them.
    private readonly List<Seg> _leftHand, _rightHand;

    /// <summary>Whether a row writes either hand: only then has the clip fingers.</summary>
    public bool WritesHands => _leftHand.Count > 0 || _rightHand.Count > 0;

    /// <summary>Whether an arm's word takes another dancer's hand: such a hand turns to that dancer (<see cref="HandsAt"/>).</summary>
    public bool JoinsHands => _leftArm.Concat(_rightArm).Any(s => s.Kind == SegKinds.Reach && s.Part is "hand" or "leftHand" or "rightHand");

    /// <summary>A hand at a moment: how far each finger is closed (degrees, 0..90) and spread, and where its row turns it (in the dancer's frame), each as much as it is said.</summary>
    private readonly record struct HandState(double Thumb, double Index, double Middle, double Ring, double Little, double Spread,
        Vec3 Fingers, double FingersShare, Vec3 Palm, double PalmShare);

    private static readonly HandState RelaxedHand = HandOf.Of(null);

    private readonly struct HandOf : IChain<HandState>
    {
        public static HandState Of(Seg? seg)
        {
            if (seg?.Shape is not { Length: >= 6 } s)
            {
                var relaxed = Vocabulary.ShapeOfHand("relaxed")!.Value;
                return new HandState(relaxed.Thumb, relaxed.Index, relaxed.Middle, relaxed.Ring, relaxed.Little, relaxed.Spread, default, 0, default, 0);
            }
            static Vec3 Way(double[]? d) => d is null ? default : new Vec3(d[0], d[1], d[2]);
            return new HandState(s[0], s[1], s[2], s[3], s[4], s[5], Way(seg.Fingers), seg.Fingers is null ? 0 : 1, Way(seg.Palm), seg.Palm is null ? 0 : 1);
        }

        public HandState Target(Seg? seg) => Of(seg);

        public HandState Blend(HandState a, HandState b, double e)
        {
            static double Mix(double x, double y, double e) => x + (y - x) * e;
            // A way one end says and the other does not comes in (or goes out) as the hand goes: it is the said one, said less.
            static (Vec3, double) Way(Vec3 x, double sx, Vec3 y, double sy, double e) =>
                sx <= 0 && sy <= 0 ? (default, 0)
                : sx <= 0 ? (y, sy * e)
                : sy <= 0 ? (x, sx * (1 - e))
                : (Vec3.Slerp(x, y, e), Mix(sx, sy, e));
            var (fingers, fingersShare) = Way(a.Fingers, a.FingersShare, b.Fingers, b.FingersShare, e);
            var (palm, palmShare) = Way(a.Palm, a.PalmShare, b.Palm, b.PalmShare, e);
            return new HandState(Mix(a.Thumb, b.Thumb, e), Mix(a.Index, b.Index, e), Mix(a.Middle, b.Middle, e), Mix(a.Ring, b.Ring, e),
                Mix(a.Little, b.Little, e), Mix(a.Spread, b.Spread, e), fingers, fingersShare, palm, palmShare);
        }

        public bool Measures => false;
        public double Distance(HandState a, HandState b) => 0;
        public bool Curves => false;
        public Vec3 Place(HandState at) => default;
        public HandState Moved(HandState at, Vec3 by) => at;
    }

    /// <summary>
    /// The hands at a moment: how each is turned on its wrist, in the room (for <see cref="Skeleton.Rotations(Vec3[], Span{Quat}, Skeleton.HandTurn, Skeleton.HandTurn)"/>),
    /// and a frame of <see cref="ClipFigure.Hands"/>.
    /// </summary>
    public (Skeleton.HandTurn Left, Skeleton.HandTurn Right, float[] Fingers) HandsAt(double t)
    {
        t = Clamp(t);
        double yaw = YawAt(t);
        Vec3 left = Vec3.Left(yaw), fwd = Vec3.Forward(yaw);
        var fingers = new float[12];
        Skeleton.HandTurn One(List<Seg> row, int at)
        {
            var ops = new HandOf();
            var hand = row.Count == 0 ? RelaxedHand : Chain<HandState, HandOf>(row, t, ref ops);
            fingers[at] = (float)Math.Round(hand.Thumb / 90, 4);
            fingers[at + 1] = (float)Math.Round(hand.Index / 90, 4);
            fingers[at + 2] = (float)Math.Round(hand.Middle / 90, 4);
            fingers[at + 3] = (float)Math.Round(hand.Ring / 90, 4);
            fingers[at + 4] = (float)Math.Round(hand.Little / 90, 4);
            fingers[at + 5] = (float)Math.Round(hand.Spread, 3);
            Vec3 Room(Vec3 v) => left * v.X + Vec3.Up * v.Y + fwd * v.Z;
            return new Skeleton.HandTurn(Room(hand.Fingers), hand.FingersShare, Room(hand.Palm), hand.PalmShare, Meets(at == 0 ? 1 : -1));
        }
        // The way to the dancer whose hand an arm's word holds, as long as the hand is there (an end of a line, with
        // nobody on that side: none).
        Vec3 Meets(int side)
        {
            var here = WeightAt(t);
            return Chain<Vec3>(side == 1 ? _leftArm : _rightArm, t, seg =>
            {
                // A handshake (`b.hand`, the same side, at a handshake's height: DESIGN.md 150): the palm faces the other's palm,
                // across the clasp, in toward the dancer's own middle, not the other dancer: the hands lie side by side.
                if (seg is { Kind: SegKinds.Reach, Part: "hand", Neighbor: false, Level: null } && Aim(seg, side).Other is not null)
                    return left * -side;
                if (seg is not { Kind: SegKinds.Reach } || Vocabulary.HandSide(seg.Part, side, seg.Neighbor) == 0)
                    return default;
                if (Aim(seg, side).Other is not { } other)
                    return default;   // nobody there: the palm as the arm has it
                var to = other.WeightAt(t) - here;
                to = new Vec3(to.X, 0, to.Z);
                return to.Length < 1e-6 ? default : to.Normalized();
            }, (a, b, e) => a + (b - a) * e);
        }
        var leftTurn = One(_leftHand, 0);
        var rightTurn = One(_rightHand, 6);
        return (leftTurn, rightTurn, fingers);
    }

    /// <summary>The farthest a juggling hand goes from its shoulder, metres: the elbow bent some 40 degrees (0.60 is straight).</summary>
    private const double JuggleReach = 0.575;
    /// <summary>Where a juggling hand's reach starts to be held in, metres: beyond, it comes ever more slowly up to <see cref="JuggleReach"/>.</summary>
    private const double JuggleReachSoft = 0.50;
    /// <summary>How far forward of the pelvis the shoulders lean, metres, before the juggling hands go forward with them.</summary>
    private const double JuggleLeanFree = 0.04;

    /// <summary>
    /// A juggling hand's way out from the shoulder, held in softly: as far as <see cref="JuggleReachSoft"/> as it is, and beyond
    /// ever less, never past <see cref="JuggleReach"/>. (Stopped hard there, the hand stood still where it went beyond and
    /// turned off at a sudden angle as it came back: the user, Mills' crossed throws.)
    /// </summary>
    /// <summary>How far a penguin's hand goes from the shoulder at the most, metres: the arm 0.998 of its length, the elbow bent some 7 degrees.</summary>
    private const double PenguinReach = 0.998 * (Rig.UpperArm + Rig.Forearm);
    /// <summary>How far out from the pelvis a penguin's hand is kept by the hips round its catch, metres (it catches 0.34 out).</summary>
    private const double PenguinHipClear = 0.40;
    /// <summary>Where a penguin's reach starts to be held in, metres.</summary>
    private const double PenguinReachSoft = 0.50;

    private static Vec3 SoftReach(Vec3 out_) => SoftReach(out_, JuggleReachSoft, JuggleReach);

    private static Vec3 SoftReach(Vec3 out_, double soft, double most)
    {
        double r = out_.Length;
        if (r <= soft)
            return out_;
        double room = most - soft;
        return out_ * ((soft + room * Math.Tanh((r - soft) / room)) / r);
    }
    /// <summary>How far in front of the feet Mills' balls go, metres: all the same.</summary>
    private const double MillsPlane = 0.33;
    /// <summary>Where Mills' elbows point, besides down: out to their side (in, below 0) and back, per unit down.</summary>
    /// (In 0.3 and back 0.2: the elbow went 0.16 m side to side rather than 0.25, the forearm out past it; further in, the
    /// forearms came closer than 7 cm in more frames.) Then in only 0.1 (the user: the upper arms turned in at the shoulder).
    private const double MillsElbowOut = -0.1, MillsElbowBack = 0.2;
    /// <summary>Where Mills' elbow is kept side to side: metres out from the shoulder (in, below 0), and how firmly (0..1).</summary>
    /// (12 cm in: the elbow went 0.08 m side to side rather than 0.16. Held exactly, without the turn below, it went far up
    /// and forward instead, 1.8 m a round. Then 5 cm in, held a little more loosely (MillsElbowSlack 0.045): the upper arm
    /// 15 degrees in from straight down on the whole rather than 25, the user asking for it less turned in, DESIGN.md 118.26.)
    private const double MillsElbowSide = -0.05, MillsElbowHold = 1.0;
    /// <summary>Where a takeouts' swiping elbow is kept side to side: metres out from the shoulder.</summary>
    private const double SwipeElbowSide = 0.12;
    /// <summary>Takeouts' round (DESIGN.md 118.49): the elbow's way, down and this much forward.</summary>
    private const double RoundElbowAhead = 0.6;
    /// <summary>An arm's line from the shoulder keeps this far from the middle of the head (a head's half width and an
    /// arm's: DESIGN.md 146), turned forward by at most HeadClearMost degrees.</summary>
    private const double HeadClear = 0.15, HeadClearMost = 50;
    /// <summary>An arm raised overhead points its elbow out and this many degrees back, so the palm faces forward and a
    /// little out (DESIGN.md 147).</summary>
    private const double RaisedElbowBack = 20;
    /// <summary>An arm raised to take another dancer's hand points its elbow further back (degrees), so its palm faces out
    /// toward the hand it takes, and the turn to it (Skeleton's Meet) goes all the way (DESIGN.md 148).</summary>
    private const double ReachingElbowBack = 60;
    /// <summary>How far above level an arm is raised before its elbow points wholly as RaisedElbowBack says (degrees):
    /// from level up to it the elbow goes over evenly, over as much of the arm's way as it can (DESIGN.md 147).</summary>
    private const double RaisedFully = 70;
    /// <summary>Takeouts' round: the elbow out from the shoulder at the round's start and its end (metres), and how much less
    /// far forward than the hand.</summary>
    private const double RoundElbowFrom = 0.04, RoundElbowTo = 0.14, RoundElbowBehind = 0.03;
    /// <summary>Takeouts' swipe and round: the elbow's angle kept (degrees, 180 straight), and how far down beside out the elbow points.</summary>
    private const double FixedElbowAngle = 95, FixedElbowDown = 0.7, FixedElbowOut = 0.35;
    /// <summary>Takeouts' round: the place the elbow is turned toward is a forearm below the hand and this far out on its own side
    /// (metres: straight below, the elbow came in under the shoulder, inside a character's thicker trunk, and shook).</summary>
    private const double RoundElbowAside = 0.18;
    /// <summary>How far out from the shoulder the hand is where that begins to go, and where it is gone (metres).</summary>
    private const double RoundElbowAsideFrom = 0.05, RoundElbowAsideTo = 0.30;

    /// <summary>
    /// Takeouts' round: how far out to its own side of straight below the hand the elbow is turned toward
    /// (<see cref="RoundElbowAside"/>), less as the hand itself goes out past the shoulder, none well out. Out there the arm
    /// lies out and down, nearly the way out and down beside the hand points, and what was left of that across the arm
    /// pointed straight back: as the hand came down round the outside the elbow went from below the arm to behind it and
    /// out again, the upper arm turning about itself at 600 degrees a second (the user, 2026-11-25: the arm's axis turned
    /// violently). Straight below, it stays under the arm all the way down.
    /// </summary>
    private static double ElbowAside(Vec3 hand, Vec3 shoulder, Vec3 outSide) =>
        RoundElbowAside * (1 - Smooth(Math.Clamp(((hand - shoulder).Dot(outSide) - RoundElbowAsideFrom) / (RoundElbowAsideTo - RoundElbowAsideFrom), 0, 1)));
    /// <summary>Takeouts' arc out: the upper arm's turn from straight forward (degrees, + out to its own side) before the face
    /// and out, and how far below level it is.</summary>
    private const double ArcFrom = -50, ArcTo = 70, ArcDrop = -8, ArcOpen = 60, ArcLower = 60;
    /// <summary>Takeouts: the arms, off the shoulders, softened over time by a Gaussian of this spread (seconds), so the
    /// corners where the swipe, the arc out, the opening and the way down meet are round (the user: the whole arm smooth).</summary>
    private const double TakeoutArmSoften = 0.05;
    /// <summary>Takeouts: how far forward the elbows and hands are, softened over longer than the rest (seconds; the same
    /// poses, two spreads of <see cref="TakeoutArmSoften"/> either way). The hand's way round is drawn as seen from the
    /// front, and its depth comes of whichever part has the arm: drawn in after the swipe, back as the upper arm turns out,
    /// forward again to the throw, it hopped where they met (the user, 2026-11-25).</summary>
    private const double TakeoutDepthSoften = 0.08;
    /// <summary>Seconds between the poses the takeouts' arms are softened from.</summary>
    private const double TakeoutSoftenStep = 1.0 / 30;
    /// <summary>Takeouts' round's way down: the opened elbow points back, this much out and this much down beside it (not straight down: with the hand below the shoulder, down lay along the arm and the elbow flipped out and back in a frame), and opens to this angle (degrees).</summary>
    private const double LowElbowOut = 0.6, LowElbowBack = 0.0, LowElbowDown = 1.0, LowElbowAhead = 2.5, LowElbowAngle = 120;
    /// <summary>How far off its place side to side Mills' elbow may be (metres) against how far round its circle it goes (radians).</summary>
    private const double MillsElbowSlack = 0.045, MillsElbowTurn = 0.25;
    /// <summary>How far the pelvis goes to the side with Mills' sway, per unit of the back's lean (against it, the hips out under a leaning back: with it, the body went away from the throws).</summary>
    private const double MillsLegSway = -0.4;
    /// <summary>Seconds between the nine looks either side at how a hand is held behind the back or under the leg (some 0.16 s each way).</summary>
    private const double TrickPoleStep = 0.04;
    /// <summary>How far the windmill's top hand (and the ball it holds) is drawn in toward the body, metres, as the other hand throws from under it.</summary>
    private const double WindmillDrawIn = 0.18;
    /// <summary>The head tipped back after a high ball: from how far above the head the ball begins to tip it, at how far it
    /// is tipped all the way, and how far that is (radians); and the time it is eased over (seconds, the Gaussian's spread).</summary>
    private const double HeadBackFrom = 0.3, HeadBackFull = 1.2, HeadBackMost = 20 * Math.PI / 180, HeadBackSoften = 0.15;

    // A mic in a hand (`mic right`, DESIGN.md 117). While the dancer sings, the hand is at the mouth, whatever its
    // row says; between phrases the row has the arm again, the mic in its hand. Sung by the phrase, not the
    // syllable: a singer does not take the mic down for a breath. Up a little before the first syllable (the
    // breath before it), down a little after the last.
    private const double MicJoinSeconds = 1.6, MicLeadSeconds = 0.25, MicRaiseSeconds = 0.5, MicStaySeconds = 0.3, MicLowerSeconds = 0.6;
    /// <summary>The phrases sung, in seconds: from the first syllable to the end of the last.</summary>
    private readonly List<(double From, double To)> _micPhrases = [];

    private void SetUpMic()
    {
        if (_dancer.Mic is null || _dancer.Sings is not { Count: > 0 } sung)
            return;
        foreach (var syllable in sung.OrderBy(s => s.Beat))
        {
            double from = Seconds(syllable.Beat), to = Seconds(syllable.Beat + syllable.Beats);
            if (_micPhrases.Count > 0 && from - _micPhrases[^1].To < MicJoinSeconds)
                _micPhrases[^1] = (_micPhrases[^1].From, Math.Max(_micPhrases[^1].To, to));
            else
                _micPhrases.Add((from, to));
        }
    }

    private double Seconds(double beat) => TempoMap.Seconds(_tempos, Math.Max(0, beat));

    /// <summary>
    /// The hands a word puts at a place of the body (DESIGN.md 122): for each hand and each place its row names, how much
    /// the hand is there at each frame — 1 at the word, the eased share of the way on the way to it and away from it,
    /// 0 while a mic or the juggling has the arm. Null when no row names a place.
    /// </summary>
    public List<ClipTouch>? Touches(double[] beatOfFrame)
    {
        List<ClipTouch>? touches = null;
        foreach (var (hand, isLeft, segs) in new[] { ("right", false, _rightArm), ("left", true, _leftArm) })
        {
            bool micHand = _dancer.Mic is { } mic && (mic == "both" || (mic == "left") == isLeft);
            foreach (var place in segs.Where(s => s.Kind == SegKinds.Anchor && s.Anchor is not null).Select(s => s.Anchor!).Distinct())
            {
                var weight = new List<float>(beatOfFrame.Length);
                bool any = false;
                foreach (double t in beatOfFrame)
                {
                    double w = Chain<double>(segs, t, seg => seg is { Kind: SegKinds.Anchor } && seg.Anchor == place ? 1 : 0, (a, b, e) => a + (b - a) * e);
                    if (w > 0 && micHand && _micPhrases.Count > 0)
                        w *= 1 - MicUp(t);
                    if (w > 0 && Juggling is { } juggling)
                        w *= 1 - juggling.Weight(Seconds(t));
                    weight.Add((float)Math.Round(Math.Clamp(w, 0, 1), 3));
                    any |= weight[^1] > 0;
                }
                if (any)
                    (touches ??= []).Add(new ClipTouch(hand, place, weight));
            }
        }
        return touches;
    }

    /// <summary>How far the mic is up at the mouth at beat t: 0 in the hand, 1 at the mouth.</summary>
    public double MicUp(double t)
    {
        double s = Seconds(t), up = 0;
        foreach (var (from, to) in _micPhrases)
        {
            double there = from - MicLeadSeconds, leaves = to + MicStaySeconds;
            double w = s <= there - MicRaiseSeconds || s >= leaves + MicLowerSeconds ? 0
                : s < there ? Smooth((s - there + MicRaiseSeconds) / MicRaiseSeconds)
                : s <= leaves ? 1
                : Smooth(1 - (s - leaves) / MicLowerSeconds);
            up = Math.Max(up, w);
        }
        return up;
    }

    /// <summary>
    /// Words of an arm that holds the mic that arrive while it is at the mouth: they are not seen (the mic wins).
    /// With `mic both` both arms; otherwise the one hand.
    /// </summary>
    public IEnumerable<(Seg Seg, string Channel)> MicHidden()
    {
        if (_micPhrases.Count == 0)
            return [];
        var channels = _dancer.Mic switch
        {
            "both" => new[] { Channels.LeftArm, Channels.RightArm },
            "left" => [Channels.LeftArm],
            _ => [Channels.RightArm],
        };
        var full = _micPhrases.Select(p => (From: TempoMap.Beat(_tempos, p.From - MicLeadSeconds), To: TempoMap.Beat(_tempos, p.To + MicStaySeconds))).ToList();
        return from channel in channels
               where _dancer.Tracks.ContainsKey(channel)
               from seg in _dancer.Tracks[channel]
               where seg.Kind is not (SegKinds.Hold or SegKinds.Stay)
               where full.Any(p => seg.At > p.From + 1e-6 && seg.At < p.To - 1e-6)
               select (seg, channel);
    }

    // ---- Sitting (DESIGN.md 121). `height { sit(0.45m) }`: the hips go back and down onto a seat that high and
    // carry the weight there, the feet where they stood. The row says how far the body is on the seat (0 standing,
    // 1 sitting) as it says any height: through all of the word before.
    private readonly bool _sits;
    /// <summary>Degrees the torso leans forward, over the feet, half-way down to the seat and half-way up from it: a body gets its weight over its feet to leave a seat.</summary>
    private const double SitLean = 28;

    /// <summary>How far the body is on a seat at a moment (0 standing, 1 sitting), and how high the seat is.</summary>
    private (double Share, double Seat) SitAt(double t)
    {
        if (!_sits)
            return default;
        // The seat's height weighted by the share, so that the way down from standing is to THIS seat (a standing word has none).
        var (share, sum) = Chain(_height, t, seg => seg?.Seat is { } h ? (1.0, h) : (0.0, 0.0),
            (a, b, e) => (a.Item1 + (b.Item1 - a.Item1) * e, a.Item2 + (b.Item2 - a.Item2) * e));
        return share > 1e-9 ? (Math.Min(1, share), sum / share) : default;
    }

    /// <summary>
    /// Words of the support track that move a foot while the body is on a seat or on its way to it or from it
    /// (SH2024): the seat is where the feet are, so it would slide with them.
    /// </summary>
    public IEnumerable<Seg> MovedSeated()
    {
        if (!_sits)
            yield break;
        foreach (var moves in new[] { _leftMoves, _rightMoves })
        {
            foreach (var move in moves)
            {
                if (move.Seg is null || move.T1 <= move.T0 + 1e-9 || _loop && (move.T1 < -1e-9 || move.T1 > _length + 1e-9))
                    continue;
                if (SitAt(move.T1).Share > 0.05 || SitAt((move.T0 + move.T1) / 2).Share > 0.05)
                    yield return move.Seg;
            }
        }
    }

    /// <summary>What has to hold for a loop and does not, in words for the author; null when it joins.</summary>
    public string? LoopProblem { get; private set; }
    /// <summary>Words of the support track that the way the feet stood did not allow, with the error to give.</summary>
    public List<(Seg Seg, string Code, string Message)> SupportProblems { get; } = [];

    /// <summary>Every `go` walked (DESIGN.md 132): its word, the beats it walks through, and the middle of the feet before and after.</summary>
    public List<(Seg Go, double T0, double T1, Vec3 From, Vec3 To)> Went { get; } = [];

    /// <summary>The ways of `go` that go round someone (<see cref="Solver"/>'s Passing): how far aside the middle of each is put. Null: none.</summary>
    public Dictionary<Seg, Vec3>? Bows { get; init; }

    /// <summary>
    /// Words of the support track that put a foot down on the floor while its leg's own row still
    /// holds it up (the narrower row wins, so the foot stays in the air): the landing leg of a split
    /// leap that kept its shape, a `together` under a leg still lifted behind (writing trial 19).
    /// </summary>
    public IEnumerable<(Seg Seg, string Leg, double At)> FeetHeldUp()
    {
        foreach (var (moves, legRow, leg) in new[] { (_leftMoves, _leftLeg, Channels.LeftLeg), (_rightMoves, _rightLeg, Channels.RightLeg) })
        {
            foreach (var move in moves)
            {
                if (move.Seg is null || move.LiftTo > 0 || move.Orbit)
                    continue;
                double at = move.T1;
                if (_loop && (at < -1e-9 || at > _length + 1e-9))
                    continue;
                double yaw = YawAt(at);
                if (LegShape(legRow, at, Vec3.Left(yaw), Vec3.Forward(yaw), ToePlace.Below, Vec3.Up).Weight > 0.5)
                    yield return (move.Seg, leg, at);
            }
        }
    }

    /// <summary>How far the weight goes over the floor from the first beat to the last.</summary>
    public Vec3 Travel => WeightAt(_length) - WeightAt(0);

    public Vec3 WeightAt(double t) => _built ? new Vec3(_weightX.Eval(t), 0, _weightZ.Eval(t)) : _origin;

    /// <summary>Whether this dancer walks up to <paramref name="id"/> (`go.a`) over any of the time from t0 to t1 (DESIGN.md 151).</summary>
    private bool GoesTo(string id, double t0, double t1) =>
        _dancer.Tracks.TryGetValue(Channels.Support, out var support)
        && support.Any(s => s.Kind == SegKinds.Go && s.GoTo == id && s.T0 < t1 - 1e-9 && s.T1 > t0 + 1e-9);

    /// <summary>
    /// Where a walk up to another dancer (`go.b`, DESIGN.md 151) ends, and which way the walker then faces (yaw): before the
    /// other dancer, `GoApart` between the middles of their feet, on the line from where the walker sets out, facing it.
    /// The other is where it stands when the walk ends; if it walks up to this dancer at the same time (`go.a` beside
    /// `go.b`), the two meet half-way between where they set out. (The other's place is its solution; built before this
    /// one, it is known; else its `at`, and Solvers builds everyone again once everyone's ways are known.)
    /// </summary>
    private (Vec3 To, double Face) UpTo(Seg go, FigureSolver them, Vec3 from, double yaw)
    {
        double apart = go.GoApart ?? Vocabulary.GoApart;
        bool both = them.GoesTo(_dancer.Id, go.T0, go.T1);
        var there = both ? them.WeightAt(go.T0) : them.WeightAt(go.T1);
        var line = new Vec3(there.X - from.X, 0, there.Z - from.Z);
        var way = line.Length > 1e-6 ? line.Normalized() : Vec3.Forward(yaw);
        var to = both ? (from + there) * 0.5 - way * (apart / 2) : there - way * apart;
        return (new Vec3(to.X, 0, to.Z), Math.Atan2(way.X, way.Z));
    }

    /// <summary>Whether any dancer walks up to another (`go.b`): its place is known only once the other's way is.</summary>
    /// <summary>A walk up to a dancer that ends turned by more than this (radians) is walked turned the way it goes, ending facing the dancer.</summary>
    private const double GoTurnsTo = 10 * Math.PI / 180;

    public bool WalksUpTo => _dancer.Tracks.TryGetValue(Channels.Support, out var support) && support.Any(s => s.Kind == SegKinds.Go && s.GoTo is not null);

    /// <summary>
    /// A channel's segments. A loop follows itself, so its row is laid out three times — the
    /// turn before, this one, the turn after — and only the middle one is looked at: whatever
    /// is still arriving, or already leaving, at the join comes out right without being told.
    /// </summary>
    private List<Seg> Row(string channel)
    {
        var segs = _dancer.Tracks.TryGetValue(channel, out var found) ? found : [];
        if (!_loop)
            return [.. segs];    // its own list: Build may put a seg it shortened in it
        var row = new List<Seg>();
        for (int turn = -1; turn <= 1; turn++)
        {
            foreach (var seg in segs)
            {
                var copy = seg.Clone();
                copy.T0 += turn * _length;
                copy.T1 += turn * _length;
                row.Add(copy);
            }
        }
        return row;
    }

    public void Build()
    {
        var support = _dancer.Tracks.TryGetValue(Channels.Support, out var found) ? found : [];
        var stand = new Stand
        {
            Left = _origin + Vec3.Left(_yawStart) * (ClosedWidth(0) / 2),
            Right = _origin - Vec3.Left(_yawStart) * (ClosedWidth(0) / 2),
            Weight = _origin,
            LeftYaw = _yawStart, RightYaw = _yawStart, Yaw = _yawStart,
        };

        double start = 0;
        if (_loop)
        {
            // Let the stance settle, then see what one turn of the loop does to it.
            for (int i = 0; i < 3; i++)
                Play(stand, support, 0, record: false);
            var after = stand.Clone();
            Play(after, support, 0, record: false);

            var travel = after.Weight - stand.Weight;
            if (Math.Abs(Math.IEEERemainder(after.Yaw - stand.Yaw, 2 * Math.PI)) > 1e-3)
                LoopProblem = "This loop does not join: it ends facing another way than it starts. The turns in it must add up to nothing, or to a full turn.";
            else if (((after.Left - stand.Left) - travel).Length > 0.02 || ((after.Right - stand.Right) - travel).Length > 0.02
                || Math.Abs(after.Float - stand.Float) > 1e-6)
                LoopProblem = "This loop does not join: the feet do not end as they start.";

            // Start one turn early, placed so that the weight is over the dancer's own place at beat 0.
            var back = _origin - stand.Weight - travel;
            stand.Left += back;
            stand.Right += back;
            stand.Weight += back;
            start = -_length;
        }

        _baseStart = new BaseSpan(double.NegativeInfinity, double.NegativeInfinity, stand.Base, stand.BasePoint);
        _yawStart = stand.Yaw;
        _leftYawStart = stand.LeftYaw;
        _rightYawStart = stand.RightYaw;
        _leftStart = stand.Left;
        _rightStart = stand.Right;
        _weightX.Add(start, stand.Weight.X);
        _weightZ.Add(start, stand.Weight.Z);
        _float.Add(start, stand.Float);
        _weightTime = _floatTime = start;

        if (_loop)
        {
            for (int turn = -1; turn <= 1; turn++)
                Play(stand, support, turn * _length, record: true);
        }
        else
        {
            Play(stand, support, 0, record: true);
        }
        // A leg let go (`skip` in its row) over a step of its foot is all let go when that step lands: the foot
        // cannot be on the floor and still a third held up. A skip longer than the landing is the time the leg
        // had, not the time it takes (writing trial 24: `side.down(45):1/2 skip:3/2` over an assemblé's landing).
        foreach (var (moves, legRow) in new[] { (_leftMoves, _leftLeg), (_rightMoves, _rightLeg) })
        {
            for (int i = 0; i < legRow.Count; i++)
            {
                var seg = legRow[i];
                if (seg.Kind != SegKinds.Release)
                    continue;
                var landing = moves.FirstOrDefault(m => m.Seg is not null && m.LiftTo <= 0 && !m.Orbit
                    && m.T1 > seg.T0 + 1e-9 && m.T1 < seg.T1 - 1e-9);
                if (landing is null)
                    continue;
                var early = seg.Clone();
                early.T1 = landing.T1;
                legRow[i] = early;
            }
        }
        // A sissonne pushes off both feet: the leg thrown out leaves the floor with the other, and opens in
        // the air. Its word into the shape, begun on the floor before the take-off, starts at the take-off
        // and arrives as written (it slid the foot 30 cm out along the floor through the bend: DESIGN.md 85.6).
        foreach (var (left, up, land) in _thrown)
        {
            var legRow = left ? _leftLeg : _rightLeg;
            for (int i = 0; i < legRow.Count; i++)
            {
                var seg = legRow[i];
                if (seg.Kind is SegKinds.Hold or SegKinds.Release or SegKinds.Stay || seg.T0 >= up - 1e-9 || seg.T1 <= up + 1e-9 || seg.T1 > land + 1e-9)
                    continue;
                // Only a leg that comes off the floor: one already held up was never pushing.
                if (LegShape(legRow, seg.T0, Vec3.Left(_yawStart), Vec3.Forward(_yawStart), ToePlace.Below, Vec3.Up).Weight > 1e-6)
                    continue;
                var late = seg.Clone();
                late.T0 = up;
                legRow[i] = late;
            }
        }
        _built = true;
    }

    // ---- Off the feet (DESIGN.md 128): what carries the weight, and where on the floor, from when to when.

    /// <summary>The weight on <paramref name="Kind"/> (`hands`, `head`, `back` … `feet`) at <paramref name="Point"/> of the floor: going there from T0, there at T1, until the next.</summary>
    private readonly record struct BaseSpan(double T0, double T1, string Kind, Vec3 Point);

    private readonly List<BaseSpan> _bases = [];
    private BaseSpan _baseStart = new(double.NegativeInfinity, double.NegativeInfinity, Stand.Feet, default);

    private static string BaseName(string kind) => kind switch
    {
        "leftHand" => "left hand", "rightHand" => "right hand", "leftKnee" => "left knee", "rightKnee" => "right knee", _ => kind,
    };

    /// <summary>
    /// What carries the weight at a moment: all of it on <c>To</c> when <c>Share</c> is 1; on its way from <c>From</c>
    /// while a word of the steps takes it there.
    /// </summary>
    private (BaseSpan From, BaseSpan To, double Share) BaseAt(double t)
    {
        if (_bases.Count == 0)
            return (_baseStart, _baseStart, 1);
        int at = -1;
        for (int i = 0; i < _bases.Count && _bases[i].T0 <= t; i++)
            at = i;
        if (at < 0)
            return (_baseStart, _baseStart, 1);
        var to = _bases[at];
        if (t >= to.T1 || to.T1 <= to.T0)
            return (to, to, 1);
        return (at > 0 ? _bases[at - 1] : _baseStart, to, (t - to.T0) / (to.T1 - to.T0));
    }

    /// <summary>Whether something other than the feet carries the weight at a moment, or takes it or gives it back.</summary>
    public bool OffTheFeetAt(double t)
    {
        if (!LeavesTheFeet)
            return false;
        var (from, to, _) = BaseAt(Clamp(t));
        return from.Kind != Stand.Feet || to.Kind != Stand.Feet;
    }

    /// <summary>Whether the dancer is ever off its feet: only then is anything of this asked.</summary>
    private bool LeavesTheFeet => _bases.Count > 0 || _baseStart.Kind != Stand.Feet;

    /// <summary>
    /// Plays the support track once, in order, and writes down what it implies: where each
    /// foot moves and when, where the weight is at each landing, the facing, the height.
    /// </summary>
    /// <summary>
    /// A `go` (DESIGN.md 132): the longest step of its walk before it is said to be stretched (SH2026), metres, and how
    /// far behind the other foot (or in front of it) a foot lands that crosses it on a sideways way; and how near the
    /// other foot's line a foot that walks on (forward, back) may land.
    /// </summary>
    private const double GoStride = 0.7, GoCross = 0.12, GoBeside = 0.1;

    /// <summary>
    /// A `go` walked facing as the dancer faces: how far a step may put a foot from the other, metres; under how
    /// many seconds a step is quick; and how far a quick step straight ahead may reach. Else the walk is turned the way it goes.
    /// </summary>
    private const double GoReach = 0.72, GoQuick = 0.4, GoQuickReach = 0.6;

    /// <summary>
    /// A `go`: how far back a step facing forward may put a foot (longer ones turned the shin 46 degrees in a frame), and
    /// how fast a walk may go, metres a second: a step is no longer than that covers in its time (0.4 m for a step
    /// of a quarter of a second; at 0.5 m the foot behind was left behind and snatched up).
    /// </summary>
    private const double GoBack = 0.45, GoSpeed = 1.8;

    /// <summary>
    /// How far aside a bowed way of a `go` is, of its most, at u of the way (0..1): it leaves and arrives along the
    /// straight line, and is all the way aside in the middle. (As a parabola it arrived steeply: bowed 0.9 m over 2 m,
    /// the last step was 0.64 m backward, and the foot closing from there was snatched up.)
    /// </summary>
    /// <summary>The bow a `go` is written with: toward the audience or upstage (`front`, `back`), or to the walker's own right or left of the way (`right`, `left`); none: zero.</summary>
    internal static Vec3 GoWritten(Seg go, Vec3 along) =>
        go.BowAside is { } aside && along.Length > 1e-6 ? -Vec3.Left(Math.Atan2(along.X, along.Z)) * aside : new Vec3(0, 0, go.Bow ?? 0);

    internal static double GoBow(double u) => Math.Pow(Math.Sin(Math.PI * Math.Clamp(u, 0, 1)), 2);

    private void Play(Stand s, List<Seg> support, double offset, bool record)
    {
        // A step straight after a step: the body goes on over the feet, not stopping at each landing (DESIGN.md 90).
        bool flowing = false;
        void Weight(double t0, double t1, Vec3 to)
        {
            if (record)
            {
                if (t0 > _weightTime && !flowing)
                {
                    // Nothing was written since the last key: stay there until this segment starts.
                    _weightX.Add(t0, s.Weight.X);
                    _weightZ.Add(t0, s.Weight.Z);
                }
                _weightX.Add(t1, to.X);
                _weightZ.Add(t1, to.Z);
                _weightTime = t1;
            }
            s.Weight = to;
        }

        void Float(double t0, double t1, double to)
        {
            if (record)
            {
                if (t0 > _floatTime)
                    _float.Add(t0, s.Float);
                _float.Add(t1, to);
                _floatTime = t1;
            }
            s.Float = to;
        }

        // A move sets out from as high as the foot is held, and ends on the floor, or held at `held`.
        Seg? current = null;
        void Move(bool isLeft, FootMove move, double held = 0)
        {
            move.LiftFrom = isLeft ? s.LeftUp : s.RightUp;
            move.LiftTo = held;
            move.Seg = current;
            if (record)
                (isLeft ? _leftMoves : _rightMoves).Add(move);
            if (isLeft)
            {
                s.Left = move.To;
                s.LeftYaw = move.YawTo;
                s.LeftUp = held;
            }
            else
            {
                s.Right = move.To;
                s.RightYaw = move.YawTo;
                s.RightUp = held;
            }
        }

        void Turn(double t0, double t1, double angle)
        {
            if (record)
                _turns.Add((t0, t1, s.Yaw, s.Yaw + angle));
            s.Yaw += angle;
        }

        // How far (0..0.85 of the way from the middle) the weight goes toward one foot. Only as far as the hips sink
        // 3 cm below where the dancer stands (DESIGN.md 86.4): in a wide stance the other leg is all but straight
        // already, and every cm toward the foot costs height (`shift.right` 0.7 m apart was a side lunge, the knee at
        // 75°). A lunge is written in the height row, and then the hips go on over the foot.
        double ShareOver(bool onLeft, double at)
        {
            var middle = (s.Left + s.Right) * 0.5;
            double share = 0.85;
            var hipLeft = Vec3.Left(s.Yaw) * Rig.HipHalf;
            double full = Rig.Leg * Rig.StraightLeg;
            double Reach(Vec3 hip, Vec3 foot)
            {
                double d = (new Vec3(hip.X, 0, hip.Z) - new Vec3(foot.X, 0, foot.Z)).Length;
                return Math.Sqrt(Math.Max(0.04, full * full - d * d));
            }
            double StandAt(Vec3 q) => Math.Min(Reach(q + hipLeft, s.Left), Reach(q - hipLeft, s.Right));
            // The far leg straightens out of the bend the height row stands in then (soft knees, a `low`: Core),
            // and then the hips may sink 3 cm more below where they stand.
            double level = Chain(_height, at, x => x?.Level ?? 0, (a, b, e) => a + (b - a) * e, Dist);
            double softness = Chain(_height, at, x => x is { Straight: true } ? 0.0 : 1.0, (a, b, e) => a + (b - a) * e, Dist);
            double drop = Math.Max(softness * Rig.Leg * (Rig.StraightLeg - Rig.BentShare(Rig.Thigh, Rig.Shin, Rig.SoftKnee)), Rig.LowDrop * Math.Max(0, -level));
            double floor = StandAt(middle) - drop - 0.03;
            var foot = onLeft ? s.Left : s.Right;
            if (StandAt(Vec3.Lerp(middle, foot, share)) < floor)
            {
                double lo = 0, hi = share;
                for (int i = 0; i < 20; i++)
                {
                    double mid = (lo + hi) / 2;
                    if (StandAt(Vec3.Lerp(middle, foot, mid)) < floor) hi = mid; else lo = mid;
                }
                share = lo;
            }
            return share;
        }

        static double StepLift(Vec3 from, Vec3 to) => Math.Clamp(0.05 + 0.12 * (to - from).Length, 0.06, 0.15);
        Vec3 Outward(bool isLeft) => Vec3.Left(s.Yaw) * (isLeft ? 1 : -1);

        // A leg's `down` puts a foot left in the air (after a hop or a leap) on the floor, beside the
        // foot it stands on at standing width; the weight stays where it is (DESIGN.md 78.4). Its
        // row's `down` words, in this play's time, in order.
        var downs = new[] { (Left: true, Row: _leftLeg), (Left: false, Row: _rightLeg) }
            .SelectMany(leg => leg.Row.Where(d => IsDown(d) && d.T1 > offset + 1e-9 && d.T1 <= offset + _length + 1e-9)
                                      .Select(d => (leg.Left, Seg: d)))
            .OrderBy(d => d.Seg.T1).ToList();
        int nextDown = 0;
        void PutDown(double until)
        {
            for (; nextDown < downs.Count && downs[nextDown].Seg.T1 <= until + 1e-9; nextDown++)
            {
                var (isLeft, down) = downs[nextDown];
                if ((isLeft ? s.LeftUp : s.RightUp) <= 0 || s.On == 'B' || (s.On == 'L') == isLeft)
                    continue;
                var standing = isLeft ? s.Right : s.Left;
                var place = standing + Vec3.Left(s.Yaw) * (isLeft ? Rig.Stance : -Rig.Stance);
                current = null;
                // Not before the foot has finished being put in the air.
                var moves = isLeft ? _leftMoves : _rightMoves;
                double from = record && moves.Count > 0 ? Math.Max(down.T0, Math.Min(down.T1, moves[^1].T1)) : down.T0;
                Move(isLeft, new FootMove
                {
                    T0 = from, T1 = down.T1, From = isLeft ? s.Left : s.Right, To = place,
                    YawFrom = isLeft ? s.LeftYaw : s.RightYaw, YawTo = s.Yaw,
                });
            }
        }

        // A `go` (DESIGN.md 132) is the steps that walk the dancer from where it stands, now, to its place: made here,
        // where that is known, and then they are steps like any written. The way is a line, or bowed (by the writer, or
        // to pass someone). The last step closes the feet at standing width on the place, on the word's beat.
        //
        // Two ways of walking it. A place near enough is walked facing as the dancer faces, a step a beat: forward,
        // back, or sideways with the feet crossing (a grapevine). A place too far for that is walked as people
        // walk: the first steps turn the body the way it goes, it walks forward (two steps a beat when one would be
        // too long), and the last steps turn it back to face as it faced. (Quick steps sideways or backward are not
        // made: a leg left behind a body that goes on is snatched up, the shin turning 50 degrees in a frame.)
        List<Seg> Walk(Seg go)
        {
            double room = go.T1 - go.T0;
            var to = new Vec3(go.ToX ?? 0, 0, go.ToZ ?? 0);
            Vec3 fwd = Vec3.Forward(s.Yaw), leftward = Vec3.Left(s.Yaw);
            var from = (s.Left + s.Right) * 0.5;
            // Up to a dancer (`go.b`, DESIGN.md 151): before it, face to face, and turned to it on arriving.
            double endTurn = 0;
            if (go.GoTo is { } who && _others(who) is { } them)
            {
                double face;
                (to, face) = UpTo(go, them, from, s.Yaw);
                endTurn = Math.IEEERemainder(face - s.Yaw, 2 * Math.PI);
            }
            var travel = to - from;
            var bow = Bows is not null && Bows.TryGetValue(go, out var round) ? round : GoWritten(go, travel);
            Vec3 At(double u) => from + travel * u + bow * GoBow(u);
            bool stands = Math.Abs((s.Left - s.Right).Dot(leftward) - Rig.Stance) < 0.02 && Math.Abs((s.Left - s.Right).Dot(fwd)) < 0.02;
            // Already made (the first word of a score: the formation it starts in), off the feet (the switch says so), or there.
            if (room <= 1e-9 || s.Base != Stand.Feet)
                return [go];
            if (travel.Length < 0.02 && stands && Math.Abs(endTurn) < 0.01)
                return [];
            if (record && offset == 0)
                Went.Add((go, go.T0, go.T1, from, to));

            // How long the way is, along its bow.
            double length = 0;
            for (int i = 1; i <= 16; i++)
                length += (At(i / 16.0) - At((i - 1) / 16.0)).Length;
            double perSecond = PerSecond(go.T0 + offset);

            // One of the walk's steps: a foot put from the other one, as a written step is, landing at `lands`.
            Seg Step(int slot, int slots, bool first, bool isLeft, double dx, double dz, double turn)
            {
                double step = room / slots, lands = go.T0 + slot * step;
                double lead = first ? Math.Min(step / 2, BinderRun.StepSeconds * perSecond) : Math.Min(step * BinderRun.WalkSwing, BinderRun.WalkSeconds * perSecond);
                var sub = go.Clone();
                (sub.ToX, sub.ToZ, sub.Bow, sub.BowAside, sub.Steps, sub.GoTo, sub.GoApart) = (null, null, null, null, null, null, null);
                (sub.T0, sub.T1, sub.At, sub.Until) = (lands - lead, lands, lands, lands + step);
                (sub.Kind, sub.Foot, sub.Dx, sub.Dz, sub.TurnDeg, sub.Stance) = (SegKinds.Step, isLeft ? "left" : "right", dx, dz, turn * 180 / Math.PI, false);
                return sub;
            }

            // The last one: the other foot closes beside the one that arrived, on the word's beat.
            Seg Close(int slots)
            {
                double step = room / slots;
                var sub = go.Clone();
                (sub.ToX, sub.ToZ, sub.Bow, sub.BowAside, sub.Steps, sub.GoTo, sub.GoApart) = (null, null, null, null, null, null, null);
                (sub.T0, sub.T1, sub.At, sub.Until) = (go.T1 - Math.Min(step * BinderRun.WalkSwing, BinderRun.WalkSeconds * perSecond), go.T1, go.T1, go.Until);
                (sub.Kind, sub.Spread) = (SegKinds.Together, Rig.Stance);
                return sub;
            }

            // Facing as it faces: n landings a step apart, the last one the close. How far the longest step puts a foot from the other.
            (List<Seg> Steps, double Reach, bool Ahead) Facing(int n)
            {
                var steps = new List<Seg>();
                // Which foot first. The foot on the side the way arrives going to takes the last step before the close
                // (the other, arriving last, would stand crossed); going straight on, the foot that carries no weight.
                var arrives = to - At(15.0 / 16);
                bool sideways = Math.Abs(arrives.Dot(leftward)) > 0.05 * arrives.Length;
                bool leads = arrives.Dot(leftward) > 0;   // the left foot is on the side it arrives going to
                bool isLeft = sideways ? (n - 1) % 2 == 1 ? leads : !leads : s.On == 'L' ? false : s.On == 'R' || leads;
                Vec3 left = s.Left, right = s.Right;
                double reach = 0;
                bool ahead = true;
                for (int i = 1; i < n; i++, isLeft = !isLeft)
                {
                    var own = isLeft ? leftward : -leftward;
                    var other = isLeft ? right : left;
                    var apart = At((double)i / (n - 1)) + own * (Rig.Stance / 2) - other;
                    double dx = apart.Dot(own), dz = apart.Dot(fwd);
                    // A foot that would land on the other one, or past it, goes behind it (or in front, when it is going
                    // forward); one that walks on (forward, back) lands beside the other's line, and the other foot,
                    // whose side the way goes to, makes up the rest.
                    if (dx < 0.06 && Math.Abs(dz) < GoCross)
                        dz = dz > 0.03 ? GoCross : -GoCross;
                    else if (dx < GoBeside && Math.Abs(dz) >= GoCross && i < n - 1)
                        dx = GoBeside;
                    var landed = other + own * dx + fwd * dz;
                    if (isLeft) left = landed; else right = landed;
                    reach = Math.Max(reach, Math.Sqrt(dx * dx + dz * dz));
                    ahead &= dz > 0.05 && dx is > 0.09 and < 0.35;
                    steps.Add(Step(i, n, i == 1, isLeft, dx, dz, 0));
                }
                steps.Add(Close(n));
                return (steps, reach, ahead);
            }

            // Turned the way it goes: of n landings a step apart, an even number of steps (the first on the side it
            // turns to, the last on the side it turns back to) and the close; with one landing over, it sets out a step later.
            // How many steps before the close, of n landings. Arriving sideways, the foot on the side it goes to takes the
            // first step (it is the side the body turns to) and the last (the other, arriving last, would stand crossed):
            // an odd number.
            var comes = to - At(15.0 / 16);
            bool comesSideways = Math.Abs(comes.Dot(leftward)) > 0.05 * comes.Length;
            int Strides(int n) => !comesSideways || (n - 1) % 2 == 1 ? n - 1 : n - 2;
            // How far along the way each step lands: the first and the last are short ones (a body setting out, and
            // turning as it does, does not take a whole stride), the ones between are alike.
            const double Short = 0.6, Last = 0.35;
            double Whole(int m) => m <= 2 ? m : m - 2 + Short + Last;
            double Along(int k, int m) => m <= 2 ? (double)k / m : k >= m ? 1 : (Short + (k - 1)) / Whole(m);

            List<Seg>? Turned(int n)
            {
                int m = Strides(n);
                if (m < 2)
                    return null;
                var steps = new List<Seg>();
                // Which way the body faces after each step: along the way, no more than 100 degrees turned in a step,
                // and square again a step before the last: the last step is taken facing as it will stand (turning back
                // on it, a bowed way made it a step backward and round at once, and the shin turned 50 degrees in a frame).
                const double Most = 100 * Math.PI / 180;
                var yaws = new double[m + 1];
                yaws[0] = s.Yaw;
                yaws[m] = s.Yaw + endTurn;   // as it faced, or turned to the dancer it walked up to
                double before = 0;
                for (int k = 1; k < m; k++)
                {
                    double u = Along(k, m);
                    var way = At(Math.Min(1, u + 0.5 / m)) - At(Math.Max(0, u - 0.5 / m));
                    double turned = Math.IEEERemainder(Math.Atan2(way.X, way.Z) - s.Yaw, 2 * Math.PI);
                    if (k > 1 && Math.Abs(turned - before) > Math.PI)
                        turned -= 2 * Math.PI * Math.Sign(turned - before);   // round the same way as the step before
                    // No more than Most a step from the way it set out, nor from the way it will stand.
                    double lo = Math.Max(-Most * k, endTurn - Most * (m - k)), hi = Math.Min(Most * k, endTurn + Most * (m - k));
                    before = turned;
                    yaws[k] = s.Yaw + (lo <= hi ? Math.Clamp(turned, lo, hi) : (lo + hi) / 2);
                }
                bool isLeft = comesSideways ? comes.Dot(leftward) > 0
                    : Math.Abs(yaws[1] - s.Yaw) > 0.05 ? yaws[1] > s.Yaw : s.On == 'L' ? false : s.On == 'R' || travel.Dot(leftward) > 0;
                Vec3 left = s.Left, right = s.Right;
                for (int k = 1; k <= m; k++, isLeft = !isLeft)
                {
                    Vec3 ahead = Vec3.Forward(yaws[k]), own = Vec3.Left(yaws[k]) * (isLeft ? 1 : -1);
                    var other = isLeft ? right : left;
                    var apart = At(Along(k, m)) + own * (Rig.Stance / 2) - other;
                    double dx = apart.Dot(own), dz = apart.Dot(ahead);
                    if (dx < GoBeside && k < m)
                        dx = GoBeside;
                    var landed = other + own * dx + ahead * dz;
                    if (isLeft) left = landed; else right = landed;
                    steps.Add(Step(n - 1 - m + k, n, k == 1, isLeft, dx, dz, yaws[k] - yaws[k - 1]));
                }
                steps.Add(Close(n));
                return steps;
            }

            // How long a step may be: a walking stride, and no longer than a body walking fast covers in the time of one
            // step (quick steps are short ones).
            double Reaches(int n) => Math.Min(GoStride, GoSpeed * room / n / perSecond);

            // One step a beat; but no more of them than steps of 15 cm make (a place 10 cm away is a step and a close).
            int beat = go.Steps ?? Math.Min(Math.Max(2, (int)Math.Round(room)), Math.Max(2, (int)Math.Ceiling(length / 0.15) + 1));
            var facing = Facing(beat);
            double seconds = room / beat / perSecond;
            List<Seg> walk = facing.Steps;
            double stride = length / (beat - 1), reaches = Reaches(beat);
            // Near enough to walk facing so: no step longer than a foot is put from the other (backward, less), and
            // none of them quick unless they go straight ahead.
            // Turned to a dancer on arriving (`go.b`): walked turned, which ends facing the way it will stand.
            bool turns = Math.Abs(endTurn) > GoTurnsTo;
            if (turns || facing.Reach > GoReach || facing.Steps.Any(x => x.Dz < -GoBack) || (seconds < GoQuick && !(facing.Ahead && facing.Reach <= GoQuickReach)))
            {
                // Too far: turned the way it goes, a step a beat, or two a beat when those would be too long.
                int quick = Math.Max(3, (int)Math.Round(room * 2));
                int n = go.Steps ?? (Strides(beat) >= 2 && length / Whole(Strides(beat)) <= Reaches(beat) ? beat : quick);
                // (A short way that is to end turned still needs two strides to turn in.)
                for (int tries = 0; tries < 3 && turns && go.Steps is null && Turned(n) is null; tries++)
                    n++;
                if (Turned(n) is { } turned)
                    (walk, stride, reaches) = (turned, length / Whole(Strides(n)), Reaches(n));
            }
            if (record && stride > reaches + 1e-6)
                SupportProblems.Add((go, "SH2026", FormattableString.Invariant(
                    $"This walk is {length:0.##} m in {room / perSecond:0.##} s ({length * perSecond / room:0.#} m/s; a brisk walk is 1.4) and {walk.Count} steps, the last one closing: {stride:0.##} m a step, and a step this quick reaches {reaches:0.##} m. Give it more time (the word before it is the time it walks in){(go.Steps is null ? "" : ", or other steps (`steps(N)`: fewer are longer and slower, more are shorter and quicker)")}.")));
            return walk;
        }


        // The words as they are played: a `go` is its steps.
        IEnumerable<Seg> Words()
        {
            foreach (var word in support)
            {
                if (word.Kind != SegKinds.Go)
                {
                    yield return word;
                    continue;
                }
                foreach (var made in Walk(word))
                    yield return made;
            }
        }

        // In a loop the word before the first is the last (of the turn before).
        Seg? previous = _loop && support.Count > 0 ? support[^1] : null;
        foreach (var seg in Words())
        {
            // A `down` that has arrived before this word sets out has put its foot on the floor.
            PutDown(seg.T0 + offset);
            double gap = previous is null ? 1 : seg.At - previous.Until;
            if (_loop && gap < -1e-6)
                gap += _length;
            double previousEnd = previous is null || (_loop && seg == support[0]) ? offset + Math.Min(0, seg.T0) : previous.T1 + offset;
            flowing = previous is not null && BinderRun.Walks(previous) && BinderRun.Walks(seg) && seg.T1 > seg.T0 + 1e-9 && Math.Abs(gap) < 1e-6;
            var previous2 = previous;   // the word before this one
            previous = seg;
            current = seg;
            double t0 = seg.T0 + offset, t1 = seg.T1 + offset;
            var fwd = Vec3.Forward(s.Yaw);
            var leftward = Vec3.Left(s.Yaw);

            // Off the feet (DESIGN.md 128) the feet do nothing of their own: a step, a jump, a shift wants them under the body.
            if (s.Base != Stand.Feet && seg.Kind is SegKinds.Step or SegKinds.Together or SegKinds.Jump or SegKinds.Shift or SegKinds.Go)
            {
                if (record)
                    SupportProblems.Add((seg, "SH2025", $"The weight is on the {BaseName(s.Base)} here, not on the feet: this word of the steps needs them under the body. Stand up first (`feet`, where the weight is, or `feet.back(0.5m)`), or move the legs in their own rows (`legs`, `leftLeg`, `rightLeg`)."));
                Weight(t0, t1, s.Weight);
                continue;
            }

            switch (seg.Kind)
            {
                case SegKinds.Base:
                {
                    // The weight goes onto another part of the body (or back onto the feet), put on the floor from
                    // where the weight was. The body's way there is the trunk's (BaseAt, TrunkAt): here only where.
                    var was = s.Base == Stand.Feet ? (s.Left + s.Right) * 0.5 : s.BasePoint;
                    var to = was + fwd * seg.Dz + leftward * seg.Dx;
                    string onto = seg.Base ?? Stand.Feet;
                    if (onto == Stand.Feet)
                    {
                        // The feet are where they will stand as the way back begins: nobody saw them go.
                        var half = leftward * (Rig.Stance / 2);
                        current = null;   // (not a step of a foot: nothing for a leg's row to hold up)
                        Move(true, new FootMove { T0 = t0, T1 = t0, From = s.Left, To = to + half, YawFrom = s.LeftYaw, YawTo = s.Yaw });
                        Move(false, new FootMove { T0 = t0, T1 = t0, From = s.Right, To = to - half, YawFrom = s.RightYaw, YawTo = s.Yaw });
                        s.On = 'B';
                    }
                    if (record)
                        _bases.Add(new BaseSpan(t0, t1, onto, to));
                    Weight(t0, t1, to);
                    (s.Base, s.BasePoint) = (onto, to);
                    break;
                }

                case SegKinds.Go:
                {
                    // Already made (the first word of a score): the dancer stands on its place in the formation.
                    // (A `go` with time to walk in is its steps: Walk.)
                    var to = new Vec3(seg.ToX ?? 0, 0, seg.ToZ ?? 0);
                    // (Before a dancer, `go.b`: there, facing it.)
                    if (seg.GoTo is { } who && _others(who) is { } them)
                    {
                        (to, var face) = UpTo(seg, them, (s.Left + s.Right) * 0.5, s.Yaw);
                        s.Yaw = face;
                        leftward = Vec3.Left(s.Yaw);
                    }
                    var half = leftward * (Rig.Stance / 2);
                    current = null;
                    Move(true, new FootMove { T0 = t0, T1 = t0, From = s.Left, To = to + half, YawFrom = s.LeftYaw, YawTo = s.Yaw });
                    Move(false, new FootMove { T0 = t0, T1 = t0, From = s.Right, To = to - half, YawFrom = s.RightYaw, YawTo = s.Yaw });
                    s.On = 'B';
                    Weight(t0, t1, to);
                    break;
                }

                case SegKinds.Step:
                {
                    bool isLeft = seg.Foot == "left";
                    if (seg.Stance)
                    {
                        // A pose is a way of standing: a body that already stands so moves nothing.
                        var apart = (isLeft ? s.Left : s.Right) - (isLeft ? s.Right : s.Left);
                        if (Math.Abs(apart.Dot(fwd) - seg.Dz) < 0.02 && Math.Abs(apart.Dot(isLeft ? leftward : -leftward) - seg.Dx) < 0.02)
                        {
                            Weight(t0, t1, s.Weight);
                            break;
                        }
                    }
                    if (seg.Kept is { } kept)
                    {
                        // A loop's first step, already made at its start: standing so already, no foot moves, and
                        // the weight goes back between the feet over all of the word before, as a shift does.
                        var apart = (isLeft ? s.Left : s.Right) - (isLeft ? s.Right : s.Left);
                        if (Math.Abs(apart.Dot(fwd) - seg.Dz) < 0.02 && Math.Abs(apart.Dot(isLeft ? leftward : -leftward) - seg.Dx) < 0.02
                            && Math.Abs((isLeft ? s.LeftYaw : s.RightYaw) - s.Yaw) < 0.02)
                        {
                            s.On = 'B';
                            Weight(kept + offset, t1, (s.Left + s.Right) * 0.5);
                            break;
                        }
                    }
                    if (seg.TurnDeg != 0)
                    {
                        // Turning during the step: the standing foot swivels where it is, and the
                        // step lands where it would have after the turn.
                        double angle = seg.TurnDeg * Math.PI / 180;
                        var standing = isLeft ? s.Right : s.Left;
                        double standingYaw = isLeft ? s.RightYaw : s.LeftYaw;
                        Move(!isLeft, new FootMove
                        {
                            T0 = t0, T1 = t1, From = standing, To = standing, YawFrom = standingYaw, YawTo = standingYaw + angle,
                            Orbit = true, Pivot = standing, Angle = angle,
                        });
                        Turn(t0, t1, angle);
                        fwd = Vec3.Forward(s.Yaw);
                        leftward = Vec3.Left(s.Yaw);
                    }
                    var from = isLeft ? s.Left : s.Right;
                    var other = isLeft ? s.Right : s.Left;
                    var apartTo = fwd * seg.Dz + (isLeft ? leftward : -leftward) * seg.Dx;
                    var target = other + fwd * seg.Dz + (isLeft ? leftward : -leftward) * seg.Dx;   // (summed in this order: the numbers of every clip before DESIGN.md 127)
                    bool moveLeft = isLeft;
                    // A pose's stance is a way of standing, not a step forward: of the two feet that can make it (the one
                    // it names going to its place, or the other going from under it), the one that leaves the dancer
                    // nearer where the steps last put it. `fifth` and `fifth@mirror` in turn stand on one spot (each named
                    // foot stepping ahead of the other, they walked 0.16 m forward every pair: DESIGN.md 127).
                    if (seg.Stance && seg.TurnDeg == 0 && t1 - t0 > 1e-9)
                    {
                        var home = s.Home ??= (s.Left + s.Right) * 0.5;
                        if ((from - apartTo * 0.5 - home).Length < (other + apartTo * 0.5 - home).Length - 1e-3)
                        {
                            (moveLeft, target) = (!isLeft, from - apartTo);
                            (from, other) = (other, from);
                        }
                    }
                    Move(moveLeft, new FootMove
                    {
                        T0 = t0, T1 = t1, From = from, To = target,
                        YawFrom = moveLeft ? s.LeftYaw : s.RightYaw, YawTo = s.Yaw, Lift = StepLift(from, target),
                        Along = Math.Clamp((target - from).Dot(fwd) / Rig.Stride, -1, 1),
                        Open = GoRound(from, target, other, Outward(moveLeft)),
                    });
                    if (t1 - t0 <= 1e-9 || seg.Stance)
                    {
                        // A step already made (the first word of a score) is a way of standing, and so is a
                        // pose's step: one stands on both feet, the weight between them (DESIGN.md 82.6; trial 23:
                        // the same guard stood 58% and 43% toward the front foot in a loop and out of one). To
                        // stand on the foot it stepped onto, a `shift` follows.
                        s.On = 'B';
                        Weight(t0, t1, (s.Left + s.Right) * 0.5);
                        break;
                    }
                    s.On = isLeft ? 'L' : 'R';
                    // At the landing the weight is between the feet, a little toward the new one.
                    // Keyed only at landings, the pelvis passes over the standing foot in mid-step.
                    // A step out of standing still: the body sets off before the foot does, as long again before it
                    // (in a `then` too: it is what a lead-in is written with): in the foot's own half second it went
                    // 1.3 to 1.6 m/s, a burst out of every start (trial 28).
                    double sets = flowing ? t0 : Math.Max(previous2 is { Kind: SegKinds.Hold } ? previous2.T0 + offset : previousEnd, t0 - (t1 - t0));
                    Weight(sets, t1, Vec3.Lerp((s.Left + s.Right) * 0.5, target, 0.3));
                    break;
                }

                case SegKinds.Together:
                {
                    // `together`: touching (the heels, turned out); `stand`: the width it says.
                    double closed = seg.Spread ?? TouchWidth(t1);
                    if (s.On != 'B')
                    {
                        bool moveLeft = s.On == 'R';
                        var from = moveLeft ? s.Left : s.Right;
                        var other = moveLeft ? s.Right : s.Left;
                        var target = other + (moveLeft ? leftward : -leftward) * closed;
                        // A shift that did not get over its foot (a wide stance: DESIGN.md 86.4) leaves the other foot
                        // with weight on it: it slides in along the floor, the weight coming with it (trial 28).
                        Move(moveLeft, new FootMove
                        {
                            T0 = t0, T1 = t1, From = from, To = target,
                            YawFrom = moveLeft ? s.LeftYaw : s.RightYaw, YawTo = s.Yaw, Lift = s.Short ? 0 : StepLift(from, target),
                            Open = GoRound(from, target, other, Outward(moveLeft)),
                        });
                    }
                    else
                    {
                        // The weight is on both feet (after a jump, a `shift.center`): neither is the free one.
                        // Two feet do not slide together at once (DESIGN.md 90; they did, trial 23 to here): the
                        // weight goes toward one first, the one it is nearer (the right when it is between them), from
                        // a little before the word sets out, as far as a `shift` goes (no deeper than 3 cm: trial 28, a
                        // 15 cm lunge out of second), and the other closes to it: lifted when the weight got over the
                        // standing foot, slid along the floor when it did not (the user, DESIGN.md 90).
                        var apart = s.Left - s.Right;
                        if (Math.Abs(apart.Dot(leftward) - closed) > 0.02 || Math.Abs(apart.Dot(fwd)) > 0.02)
                        {
                            bool moveLeft = (s.Weight - s.Left).Length > (s.Weight - s.Right).Length - 1e-6;
                            var standing = moveLeft ? s.Right : s.Left;
                            var from = moveLeft ? s.Left : s.Right;
                            var target = standing + (moveLeft ? leftward : -leftward) * closed;
                            double d = t1 - t0;
                            double over = Math.Max(previousEnd, t0 - d / 2), sets = t0 + 0.25 * d;
                            double share = ShareOver(!moveLeft, sets);
                            Weight(over, sets, Vec3.Lerp((s.Left + s.Right) * 0.5, standing, share));
                            Move(moveLeft, new FootMove
                            {
                                T0 = sets, T1 = t1, From = from, To = target,
                                YawFrom = moveLeft ? s.LeftYaw : s.RightYaw, YawTo = s.Yaw, Lift = share < OverTheFoot ? 0 : StepLift(from, target),
                                Open = GoRound(from, target, standing, Outward(moveLeft)),
                            });
                        }
                    }
                    s.Short = false;
                    s.On = 'B';
                    Weight(t0, t1, (s.Left + s.Right) * 0.5);
                    break;
                }

                case SegKinds.Shift:
                {
                    var middle = (s.Left + s.Right) * 0.5;
                    s.On = seg.Foot == "left" ? 'L' : seg.Foot == "right" ? 'R' : 'B';
                    double share = s.On == 'B' ? 0 : ShareOver(s.On == 'L', t1);
                    s.Short = s.On != 'B' && share < OverTheFoot;
                    Weight(t0, t1, s.On == 'L' ? Vec3.Lerp(middle, s.Left, share) : s.On == 'R' ? Vec3.Lerp(middle, s.Right, share) : middle);
                    break;
                }

                case SegKinds.Turn:
                {
                    var pivot = s.On == 'L' ? s.Left : s.On == 'R' ? s.Right : (s.Left + s.Right) * 0.5;
                    // Off the feet the body turns on what carries it: a headspin, a backspin, a turn on the hands.
                    if (s.Base != Stand.Feet)
                        pivot = s.BasePoint;
                    double angle = seg.TurnDeg * Math.PI / 180;
                    if (seg.Target is not null)
                    {
                        // To face another dancer: where it is when this turn ends (where it starts, if it is not solved yet).
                        var toward = (_others(seg.Target)?.WeightAt(seg.T1) ?? pivot) - pivot;
                        angle = toward.Length > 1e-6 ? Math.IEEERemainder(Math.Atan2(toward.X, toward.Z) - s.Yaw, 2 * Math.PI) : 0;
                    }
                    var newLeft = pivot + (s.Left - pivot).RotateY(angle);
                    var newRight = pivot + (s.Right - pivot).RotateY(angle);
                    var weight = pivot + (s.Weight - pivot).RotateY(angle);
                    // A foot held in the air goes round held. On both feet they swivel on the floor (lifted together, the body hung: trial 23).
                    Move(true, new FootMove
                    {
                        T0 = t0, T1 = t1, From = s.Left, To = newLeft, YawFrom = s.LeftYaw, YawTo = s.LeftYaw + angle,
                        Orbit = true, Pivot = pivot, Angle = angle, Lift = s.On is 'L' or 'B' || s.LeftUp > 0 ? 0 : 0.03,
                    }, s.LeftUp);
                    Move(false, new FootMove
                    {
                        T0 = t0, T1 = t1, From = s.Right, To = newRight, YawFrom = s.RightYaw, YawTo = s.RightYaw + angle,
                        Orbit = true, Pivot = pivot, Angle = angle, Lift = s.On is 'R' or 'B' || s.RightUp > 0 ? 0 : 0.03,
                    }, s.RightUp);
                    Turn(t0, t1, angle);
                    Weight(t0, t1, weight);
                    break;
                }

                case SegKinds.Jump:
                {
                    double duration = t1 - t0;
                    // Bend, air, give: the feet come down at Land. Of the time before it, the bend takes as long as it
                    // is deep, and that is as deep as the jump goes high (JumpShape, DESIGN.md 84.5).
                    double lands = seg.Land ?? 0.85, land = t0 + lands * duration;
                    double beforeSeconds = TempoMap.Seconds(_tempos, land) - TempoMap.Seconds(_tempos, t0);
                    double airSeconds = JumpShape.AirIn(beforeSeconds);
                    double up = beforeSeconds > 1e-9 ? land - (land - t0) * airSeconds / beforeSeconds : t0;
                    double angle = seg.TurnDeg * Math.PI / 180;
                    var leftAfter = Vec3.Left(s.Yaw + angle);
                    // The time in the air fixes the height: h = g T^2 / 8.
                    double height = JumpShape.Height(airSeconds);
                    // A height written (`hop.up(5cm)`) was given the time it needs (Binder), unless there was not so much.
                    if (seg.Rise is { } rise && duration > 1e-9)
                    {
                        if (record && height < rise - 0.005)
                            SupportProblems.Add((seg, "SH2016", FormattableString.Invariant(
                                $"There is not time enough before this {seg.Lands switch { "same" => "hop", "other" => "leap", _ => "jump" }} to rise {rise * 100:0.#} cm: it rises {height * 100:0.#} cm. Give the word before it more time.")));
                        height = Math.Min(height, rise);
                    }
                    // A jump that takes no time (in the upbeat a score starts with) has been made: the body stands as it landed.
                    bool made = duration <= 1e-9;
                    var travel = fwd * seg.Dz + leftward * seg.Dx;

                    // Onto one foot: the one it stands on (`hop`) or the one that carried no weight (`leap`).
                    // Standing on both, a `hop` lands on the foot whose leg its row does not hold in a shape
                    // as it lands (a sissonne: the other leg is thrown out; DESIGN.md 85.5). With neither leg
                    // or both held, or for a `leap`, nothing says which: the writer shifts the weight first.
                    string onto = seg.Lands ?? "both";
                    bool fromBoth = false, sissonneLeft = false;
                    if (onto != "both" && s.On == 'B')
                    {
                        bool Held(List<Seg> row) => LegShape(row, land, leftward, fwd, ToePlace.Below, Vec3.Up).Weight > 0.5;
                        bool leftHeld = Held(_leftLeg), rightHeld = Held(_rightLeg);
                        if (onto == "same" && leftHeld != rightHeld)
                        {
                            fromBoth = true;
                            sissonneLeft = rightHeld;
                        }
                        else
                        {
                            if (record)
                                SupportProblems.Add((seg, "SH2012", onto == "same"
                                    ? "Standing on both feet, a hop does not know which foot it lands on. Throw one leg out in its row as it lands (`rightLeg { side.down(45) }`: it lands on the left foot, a sissonne), or put the weight on one first (`shift.left`), or jump onto both: `jump`."
                                    : "Standing on both feet, a leap does not know which foot it lands on. Put the weight on one first: `shift.left` (a leap lands on the right foot), or for a jump from both feet onto one, a `hop` with the other leg thrown out in its row."));
                            onto = "both";
                        }
                    }

                    if (onto == "both")
                    {
                        var middle = (s.Left + s.Right) * 0.5;
                        var landing = middle + travel;
                        // A plain `jump` keeps how the feet stand to each other: apart, one ahead, crossed (a sauté in
                        // fifth lands in fifth; trial 21: it landed side by side). `apart` and `together` set the width.
                        var stood = s.Left - s.Right;
                        var fwdAfter = Vec3.Forward(s.Yaw + angle);
                        // `jump.change` mirrors it left for right: each foot keeps its side, and the one behind lands as
                        // far in front (a changement: fifth, right front, lands in fifth, left front; still crossed).
                        var half = seg.Spread is null
                            ? (leftAfter * stood.Dot(leftward) + fwdAfter * (seg.Change ? -1 : 1) * stood.Dot(fwd)) * 0.5
                            : leftAfter * ((seg.Spread is -1 ? TouchWidth(t1) : seg.Spread.Value) / 2);
                        // A stance said as a step (`jump.rightFoot.fwd(0.08m).across(0.13m)`, DESIGN.md 127): the feet land
                        // standing so about the landing, the named foot that far from the other (an échappé closing into fifth).
                        if (seg is { Foot: { } stanceFoot, StanceDx: { } stanceDx, StanceDz: { } stanceDz })
                        {
                            bool named = stanceFoot == "left";
                            var apartTo = fwdAfter * stanceDz + (named ? leftAfter : -leftAfter) * stanceDx;
                            half = apartTo * (named ? 0.5 : -0.5);
                        }
                        // Changing, the feet open in the air to pass each other at standing width, each to its own side:
                        // where one that was behind lands in front, and at every beat.
                        bool passes = seg.Change || seg.Beats > 0 || stood.Dot(fwd) * half.Dot(fwdAfter) < -1e-6;
                        double open = passes ? Math.Max(0, (Rig.Stance - Math.Min(stood.Dot(leftward), 2 * half.Dot(leftAfter))) / 2) : 0;
                        // Beats (`jump.beat`): how far ahead of the middle each foot is as it takes off and as it lands,
                        // for the air between to close the legs crossed the other way round (FootAt).
                        Vec3 foreFrom = fwd * (stood.Dot(fwd) / 2), foreTo = fwdAfter * half.Dot(fwdAfter);
                        int beats = made ? 0 : seg.Beats ?? 0;
                        Move(true, new FootMove
                        {
                            T0 = up, T1 = land, From = s.Left, To = landing + half,
                            YawFrom = s.LeftYaw, YawTo = s.Yaw + angle, Air = !made, AirHeight = height, Open = leftward * open,
                            Beats = beats, ForeFrom = foreFrom, ForeTo = foreTo,
                        });
                        Move(false, new FootMove
                        {
                            T0 = up, T1 = land, From = s.Right, To = landing - half,
                            YawFrom = s.RightYaw, YawTo = s.Yaw + angle, Air = !made, AirHeight = height, Open = leftward * -open,
                            Beats = beats, ForeFrom = -foreFrom, ForeTo = -foreTo,
                        });
                        Weight(t0, up, middle);
                        Weight(up, land, landing);
                        s.On = 'B';
                    }
                    else if (fromBoth)
                    {
                        // Off both feet together, onto one; the other leg goes where its row throws it, and when
                        // the row lets it go it is held low by the landing foot, as after a hop.
                        bool landLeft = sissonneLeft;
                        var middle = (s.Left + s.Right) * 0.5;
                        var target = (landLeft ? s.Left : s.Right) + travel;
                        var way = travel.Length > 1e-6 ? travel.Normalized() : fwd;
                        var held = target - way * 0.12 + (landLeft ? -leftAfter : leftAfter) * 0.08;
                        Move(landLeft, new FootMove
                        {
                            T0 = up, T1 = land, From = landLeft ? s.Left : s.Right, To = target,
                            YawFrom = landLeft ? s.LeftYaw : s.RightYaw, YawTo = s.Yaw + angle, Air = !made, AirHeight = height,
                        });
                        Move(!landLeft, new FootMove
                        {
                            T0 = up, T1 = land, From = landLeft ? s.Right : s.Left, To = held,
                            YawFrom = landLeft ? s.RightYaw : s.LeftYaw, YawTo = s.Yaw + angle, Air = !made, AirHeight = height,
                        }, made ? 0 : Rig.HeldFoot);
                        Weight(t0, up, middle);
                        Weight(up, land, target);
                        s.On = landLeft ? 'L' : 'R';
                        if (record && !made)
                            _thrown.Add((!landLeft, up, land));
                    }
                    else
                    {
                        bool takeoffLeft = s.On == 'L';
                        bool landLeft = onto == "same" ? takeoffLeft : !takeoffLeft;
                        var takeoff = takeoffLeft ? s.Left : s.Right;
                        // A hop comes down where it went from; a leap puts the other foot down a stride on,
                        // at its own side of standing width.
                        var target = takeoff + travel + (landLeft == takeoffLeft ? default : (landLeft ? leftAfter : -leftAfter) * Rig.Stance);
                        // The foot that does not land is held low, behind the way it went, by the landing foot.
                        var way = travel.Length > 1e-6 ? travel.Normalized() : fwd;
                        var held = target - way * 0.12 + (landLeft ? -leftAfter : leftAfter) * 0.08;
                        // The foot that carries no weight does not wait for the take-off: it leaves the floor as the
                        // bend begins (the back foot of a skip, the swinging leg of a run). Left on the floor while the
                        // body went on over the other foot, a stride behind, it was farther than the leg is long (trial 19).
                        double freeUp = made ? up : t0;
                        Move(landLeft, new FootMove
                        {
                            T0 = landLeft == takeoffLeft ? up : freeUp, T1 = land, From = landLeft ? s.Left : s.Right, To = target,
                            YawFrom = landLeft ? s.LeftYaw : s.RightYaw, YawTo = s.Yaw + angle, Air = !made, AirHeight = height,
                        });
                        Move(!landLeft, new FootMove
                        {
                            T0 = landLeft == takeoffLeft ? freeUp : up, T1 = land, From = landLeft ? s.Right : s.Left, To = held,
                            YawFrom = landLeft ? s.RightYaw : s.LeftYaw, YawTo = s.Yaw + angle, Air = !made, AirHeight = height,
                        }, made ? 0 : Rig.HeldFoot);
                        Weight(t0, up, takeoff);
                        Weight(up, land, target);
                        s.On = landLeft ? 'L' : 'R';
                    }
                    if (angle != 0)
                        Turn(up, land, angle);
                    if (record && !made)
                    {
                        // The knees bend before it as deep as the jump is high (12 cm for 16 cm of air and more; a
                        // skip of a rope bends a little, writing trial 24: 12 cm under 2.7 cm of air was a heavy
                        // bob), and give on landing up to 8 cm, less where there is no time for it. Both are
                        // measured down from standing straight: a plié the height row stands in is part of them.
                        double giveSeconds = TempoMap.Seconds(_tempos, t1) - TempoMap.Seconds(_tempos, land);
                        _jumps.Add((t0, up, land, t1, height, JumpShape.Bend(height), JumpShape.Give(height) * Math.Min(1, giveSeconds / 0.15)));
                    }
                    break;
                }


                case SegKinds.Lift or SegKinds.Land:
                {
                    // A free body hangs where it is told to: no take-off, no arc.
                    if (seg.Dz != 0 || seg.Dx != 0)
                    {
                        var glide = fwd * seg.Dz + leftward * seg.Dx;
                        Move(true, new FootMove { T0 = t0, T1 = t1, From = s.Left, To = s.Left + glide, YawFrom = s.LeftYaw, YawTo = s.LeftYaw });
                        Move(false, new FootMove { T0 = t0, T1 = t1, From = s.Right, To = s.Right + glide, YawFrom = s.RightYaw, YawTo = s.RightYaw });
                        Weight(t0, t1, s.Weight + glide);
                    }
                    else
                    {
                        Weight(t0, t1, s.Weight);
                    }
                    Float(t0, t1, seg.Kind == SegKinds.Lift ? seg.Height : 0);
                    break;
                }

                default:
                    Weight(t0, t1, s.Weight);
                    break;
            }
            // Where the steps have put the dancer: what a pose's stance is stood about (the Step case).
            if (seg.Kind != SegKinds.Hold && !(seg.Kind == SegKinds.Step && seg.Stance))
                s.Home = (s.Left + s.Right) * 0.5;
        }
        PutDown(double.MaxValue);
    }

    private static double Smooth(double u) => u * u * (3 - 2 * u);

    private static double Ease(string kind, double u) => kind switch
    {
        "linear" => u,
        // A sharp word is sharp in WHEN it moves: the binder gives it a short segment just before
        // its beat. Within that it is eased at both ends like any other: a movement that starts
        // at full speed is not one a body makes.
        _ => Smooth(u),
    };

    /// <summary>
    /// Where a part is at t, given its row of segments. A segment goes from wherever the part
    /// was when it began — the one before may not have arrived, if a narrower track took the
    /// part over — to its own target. A hold keeps the part where it was when the hold began.
    /// </summary>

    /// <summary>
    /// What a row's part is made of, for <see cref="Chain{T, TOps}"/>: where a word puts it, how it goes from one
    /// place to the next, and how far that is. A struct, taken by reference: a row read a dozen times a frame makes
    /// nothing on the heap for it (DESIGN.md 120.12; as delegates over the caller's locals, each reading made three objects).
    /// </summary>
    private interface IChain<T>
    {
        T Target(Seg? seg);
        T Blend(T a, T b, double e);
        /// <summary>Whether <see cref="Distance"/> says anything (without it a word passed through is passed at one speed either side).</summary>
        bool Measures { get; }
        double Distance(T a, T b);
        /// <summary>
        /// Whether the part is somewhere in space (<see cref="Place"/>) and can be put a little aside (<see cref="Moved"/>):
        /// a word it passes through (`@through`) is then passed on one curve, not at a corner (DESIGN.md 130).
        /// A part of one number has no corner to round, and says no.
        /// </summary>
        bool Curves { get; }
        Vec3 Place(T at);
        T Moved(T at, Vec3 by);
    }

    /// <summary>A row read with delegates: for the readings made of a method's own locals.</summary>
    private readonly struct ChainOf<T>(Func<Seg?, T> target, Func<T, T, double, T> blend, Func<T, T, double>? distance) : IChain<T>
    {
        public T Target(Seg? seg) => target(seg);
        public T Blend(T a, T b, double e) => blend(a, b, e);
        public bool Measures => distance is not null;
        public double Distance(T a, T b) => distance!(a, b);
        public bool Curves => false;
        public Vec3 Place(T at) => default;
        public T Moved(T at, Vec3 by) => at;
    }

    private static T Chain<T>(List<Seg> segs, double t, Func<Seg?, T> target, Func<T, T, double, T> blend, Func<T, T, double>? distance = null)
    {
        var ops = new ChainOf<T>(target, blend, distance);
        return Chain<T, ChainOf<T>>(segs, t, ref ops);
    }

    private static T Chain<T, TOps>(List<Seg> segs, double t, ref TOps ops) where TOps : struct, IChain<T>
    {
        int current = -1;
        for (int i = 0; i < segs.Count && segs[i].T0 <= t; i++)
            current = i;
        return ChainAt<T, TOps>(segs, current, t, ref ops, 0);
    }

    private static double Dist(double a, double b) => Math.Abs(b - a);

    private static double Dist(Vec3 a, Vec3 b)
    {
        // How far the far end goes when Blend carries one offset to the other: round the arc, and in or out.
        double la = a.Length, lb = b.Length;
        if (la < 1e-9 || lb < 1e-9)
            return Math.Abs(lb - la);
        double angle = Math.Acos(Math.Clamp(a.Dot(b) / (la * lb), -1, 1));
        return angle * (la + lb) / 2 + Math.Abs(lb - la);
    }

    /// <summary>
    /// The slopes (in each segment's own eased 0..1) at the word passed through between segs[k] and segs[k + 1],
    /// so that the part goes through it at ONE speed: 1.5 times its mean speed over both segments, as one eased
    /// way over both would at its middle, but no more than either side can take without overshooting (slope 3).
    /// </summary>
    private static (double End, double Start) ThroughSlopes<T, TOps>(List<Seg> segs, int k, ref TOps ops, int depth) where TOps : struct, IChain<T>
    {
        // In a run of words passed through, the words either side are passed at speed too, and the mean speed is the
        // speed all the way: half as fast again at every word was a pulse on every beat (DESIGN.md 130).
        // (A part that does not say how far it goes — the body tipped off its feet, a hand's fingers — is passed as it was.)
        if (!ops.Measures)
            return (1.5, 1.5);
        double m = 1.5 - (Passed(segs, k - 1) ? 0.25 : 0) - (Passed(segs, k + 1) ? 0.25 : 0);
        Seg a = segs[k], b = segs[k + 1];
        T from = ChainAt<T, TOps>(segs, k - 1, a.T0, ref ops, depth + 1), at = ops.Target(a), to = ops.Target(b);
        double da = ops.Distance(from, at), db = ops.Distance(at, to), ta = a.T1 - a.T0, tb = b.T1 - b.T0;
        if (da < 1e-9 || db < 1e-9)
            return (0, 0);
        double v = Math.Min(m * (da + db) / (ta + tb), Math.Min(3 * da / ta, 3 * db / tb));
        return (v * ta / da, v * tb / db);
    }

    /// <summary>Whether the word of segs[i] is passed through: marked so (`@through`), and the next word sets out from it at once.</summary>
    private static bool Passed(List<Seg> segs, int i) =>
        i >= 0 && i + 1 < segs.Count && segs[i] is { Ease: "through", Kind: not (SegKinds.Hold or SegKinds.Stay or SegKinds.Release) } && segs[i + 1] is var b && Math.Abs(segs[i].T1 - b.T0) < 1e-9
        && segs[i].T1 > segs[i].T0 + 1e-9 && b.Kind is not (SegKinds.Hold or SegKinds.Stay or SegKinds.Release) && b.T1 > b.T0 + 1e-9;

    private static T ChainAt<T, TOps>(List<Seg> segs, int index, double t, ref TOps ops, int depth) where TOps : struct, IChain<T>
    {
        if (index < 0 || depth > 200)
            return ops.Target(null);
        var seg = segs[index];
        if (seg.Kind == SegKinds.Hold)
            return ChainAt<T, TOps>(segs, index - 1, seg.T0, ref ops, depth + 1);
        // A hand that stays (`stay`) is held where it was from the start of the word: nothing to go to.
        if (seg.Kind == SegKinds.Stay)
            return ops.Target(seg);
        double u = seg.T1 > seg.T0 ? Math.Clamp((t - seg.T0) / (seg.T1 - seg.T0), 0, 1) : 1;
        double e = Ease(seg.Ease, u);
        // A word passed through (`@through`, DESIGN.md 86.4, 87): the way to it arrives at speed, and the way on
        // from it leaves at that same speed (ThroughSlopes). Each side is a cubic; neither overshoots.
        // Only where the next word sets out from it at once.
        {
            bool through = Passed(segs, index), fromThrough = Passed(segs, index - 1);
            if ((through || fromThrough) && u > 0 && u < 1)
            {
                var behind = fromThrough ? ThroughSlopes<T, TOps>(segs, index - 1, ref ops, depth) : default;
                var ahead = through ? ThroughSlopes<T, TOps>(segs, index, ref ops, depth) : default;
                double s0 = behind.Start, s1 = ahead.End;
                e = (u * u * u - 2 * u * u + u) * s0 + (-2 * u * u * u + 3 * u * u) + (u * u * u - u * u) * s1;
                if (ops.Curves && e < 1)
                {
                    // One speed through the word is not yet one way through it: each side goes its own way (its own arc),
                    // and where they meet the part turned a corner at full speed (DESIGN.md 130: twice the acceleration of
                    // the recording the words were read from). So the two ways are bowed a little, each by what takes
                    // the half of that corner out of it: at the word the part has the mean of the speed it came with and
                    // the speed it leaves with, from either side. The bow is nothing at both ends: the words are still
                    // passed on their beats. A way that comes straight back (a swing) stops at the word, as it does unmarked.
                    const double h = 1e-3;
                    double span = seg.T1 - seg.T0;
                    T from = ChainAt<T, TOps>(segs, index - 1, seg.T0, ref ops, depth + 1), to = ops.Target(seg);
                    Vec3 bow = default;
                    if (through && s1 > 0)
                    {
                        var next = segs[index + 1];
                        Vec3 there = ops.Place(to);
                        Vec3 arrives = (there - ops.Place(ops.Blend(from, to, 1 - h))) * (s1 / (h * span));
                        Vec3 leaves = (ops.Place(ops.Blend(to, ops.Target(next), h)) - there) * (ahead.Start / (h * (next.T1 - next.T0)));
                        bow += (leaves - arrives) * (0.5 * span * (u * u * u - u * u));
                    }
                    if (fromThrough && s0 > 0)
                    {
                        var last = segs[index - 1];
                        T earlier = ChainAt<T, TOps>(segs, index - 2, last.T0, ref ops, depth + 1);
                        Vec3 here = ops.Place(from);
                        Vec3 arrives = (here - ops.Place(ops.Blend(earlier, from, 1 - h))) * (behind.End / (h * (last.T1 - last.T0)));
                        Vec3 leaves = (ops.Place(ops.Blend(from, to, h)) - here) * (s0 / (h * span));
                        bow += (arrives - leaves) * (0.5 * span * (u * u * u - 2 * u * u + u));
                    }
                    return ops.Moved(ops.Blend(from, to, e), bow);
                }
            }
        }
        if (e >= 1)
            return ops.Target(seg);
        // (The way so far first, then where this word puts it: as the arguments of the one call were worked out.)
        T soFar = ChainAt<T, TOps>(segs, index - 1, seg.T0, ref ops, depth + 1);
        return ops.Blend(soFar, ops.Target(seg), e);
    }

    /// <summary>Two directions whose cosine is under minus this begin to go round by the front (all of it at -0.98).</summary>
    private const double OppositeFrom = 0.93;

    /// <summary>From one offset to another: the direction swings, the length changes evenly.</summary>
    private static Vec3 Blend(Vec3 a, Vec3 b, double e, Vec3 via)
    {
        if (e <= 0)
            return a;
        if (e >= 1)
            return b;
        double lengthA = a.Length, lengthB = b.Length;
        Vec3 from = a.Normalized(), to = b.Normalized(), direction;
        // Two that are opposite go round by `via` (the front), not the shorter way, which is any way. The nearer to
        // opposite, the more of that way: a line between the two ways was crossed while the ends themselves moved
        // (the arm of a body rising from a bow, sent from the belly to a hand held high: the way behind the back until
        // the ends were 0.98 opposite, and the way before the chest from the next frame, 0.7 m off; DESIGN.md 136).
        double opposite = Math.Abs(from.Dot(via)) < 0.9 ? Math.Clamp((-OppositeFrom - from.Dot(to)) / (0.98 - OppositeFrom), 0, 1) : 0;
        if (opposite >= 1)
            direction = e < 0.5 ? Vec3.Slerp(from, via, e * 2) : Vec3.Slerp(via, to, (e - 0.5) * 2);
        else if (opposite <= 0)
            direction = Vec3.Slerp(from, to, e);
        else
        {
            var round = e < 0.5 ? Vec3.Slerp(from, via, e * 2) : Vec3.Slerp(via, to, (e - 0.5) * 2);
            var mixed = Vec3.Lerp(Vec3.Slerp(from, to, e), round, opposite * opposite * (3 - 2 * opposite));
            direction = mixed.Length > 1e-6 ? mixed.Normalized() : round;
        }
        return direction * (lengthA + (lengthB - lengthA) * e);
    }

    /// <summary>
    /// A leg from one offset from the hip to another: it swings about the hip, the length changing
    /// evenly (a straight leg stays straight). A leg does not go over the top of the hip from behind
    /// to the front (or back): where the shortest way rises above both ends, it passes under, through
    /// down (a ballet dancer's leg brushes through first position).
    /// </summary>
    /// <summary>
    /// A leg off the feet from one offset from the hip to another: the shorter way round, the length changing evenly;
    /// between two ways that are opposite (a split scissored), through where the leg lies by itself.
    /// </summary>
    private static Vec3 SwingFree(Vec3 a, Vec3 b, double e, Vec3 lies)
    {
        if (e <= 0)
            return a;
        if (e >= 1)
            return b;
        double lengthA = a.Length, lengthB = b.Length, length = lengthA + (lengthB - lengthA) * e;
        if (lengthA < 1e-6 || lengthB < 1e-6)
            return Vec3.Lerp(a, b, e);
        Vec3 from = a.Normalized(), to = b.Normalized();
        if (from.Dot(to) > -0.98 || lies.Length < 1e-6)
            return Vec3.Slerp(from, to, e) * length;
        var via = lies.Normalized();
        return (e < 0.5 ? Vec3.Slerp(from, via, e * 2) : Vec3.Slerp(via, to, e * 2 - 1)) * length;
    }

    private static Vec3 LegSwing(Vec3 a, Vec3 b, double e)
    {
        if (e <= 0)
            return a;
        if (e >= 1)
            return b;
        double lengthA = a.Length, lengthB = b.Length, length = lengthA + (lengthB - lengthA) * e;
        if (lengthA < 1e-6 || lengthB < 1e-6)
            return Vec3.Lerp(a, b, e);
        Vec3 from = a.Normalized(), to = b.Normalized();
        bool over = from.Dot(to) < 0 && (from + to).Normalized().Y > Math.Max(from.Y, to.Y) + 0.05
            || from.Dot(to) < -0.98;
        if (!over)
            return Vec3.Slerp(from, to, e) * length;
        // Through down, each half in time as long as its angle.
        var down = -Vec3.Up;
        double first = Math.Acos(Math.Clamp(from.Dot(down), -1, 1)), second = Math.Acos(Math.Clamp(down.Dot(to), -1, 1));
        double split = first + second > 1e-6 ? first / (first + second) : 0.5;
        var direction = e < split ? Vec3.Slerp(from, down, e / split) : Vec3.Slerp(down, to, (e - split) / (1 - split));
        return direction * length;
    }

    /// <summary>The part of a vector square to a unit axis, as a unit vector; zero if there is none.</summary>
    private static Vec3 Across(Vec3 v, Vec3 axis)
    {
        var across = v - axis * v.Dot(axis);
        return across.Length < 1e-6 ? default : across * (1 / across.Length);
    }

    /// <summary>
    /// A direction square to one unit axis, turned with that axis onto another by the shortest
    /// turn. Null where there is no shortest turn (the axes are opposite) or nothing to carry.
    /// </summary>
    private static Vec3? Carry(Vec3 v, Vec3 from, Vec3 to)
    {
        double d = 1 + from.Dot(to);
        if (d < 1e-3 || v.Length < 1e-6)
            return null;
        return v - (from + to) * (v.Dot(to) / d);
    }

    private static Vec3 DirOf(Seg? seg, Vec3 neutral) => seg?.Dir is { } d ? new Vec3(d[0], d[1], d[2]) : neutral;

    private static Vec3 Direction(List<Seg> targets, double t, Vec3 neutral, Vec3 via, bool curves)
    {
        var ops = new DirectionOf(neutral, via, curves);
        return Chain<Vec3, DirectionOf>(targets, t, ref ops).Normalized();
    }

    private readonly struct DirectionOf(Vec3 neutral, Vec3 via, bool curves) : IChain<Vec3>
    {
        public Vec3 Target(Seg? seg) => DirOf(seg, neutral);
        public Vec3 Blend(Vec3 a, Vec3 b, double e) => FigureSolver.Blend(a, b, e, via);
        public bool Measures => true;
        public double Distance(Vec3 a, Vec3 b) => Dist(a, b);
        public bool Curves => curves;
        public Vec3 Place(Vec3 at) => at;
        public Vec3 Moved(Vec3 at, Vec3 by) => Aside(at, by);
    }

    /// <summary>A direction put a little aside: as long as it was.</summary>
    private static Vec3 Aside(Vec3 at, Vec3 by)
    {
        var moved = at + by;
        return moved.Length < 1e-6 ? at : moved * (at.Length / moved.Length);
    }

    /// <summary>Which way the figure faces, radians: what its turns have made of where it began.</summary>
    public double FacingAt(double t) => YawAt(t);

    private double YawAt(double t)
    {
        double yaw = _yawStart;
        foreach (var turn in _turns)
        {
            if (t >= turn.T1)
            {
                yaw = turn.To;
                continue;
            }
            if (t > turn.T0)
                yaw = turn.From + (turn.To - turn.From) * Smooth((t - turn.T0) / (turn.T1 - turn.T0));
            break;
        }
        return yaw;
    }

    private static void FootAt(List<FootMove> moves, Vec3 start, double startYaw, double t, out Vec3 pos, out double yaw, out double lift, out bool air, out double pitch)
    {
        pos = start;
        yaw = startYaw;
        lift = 0;
        air = false;
        pitch = 0;
        foreach (var move in moves)
        {
            if (t >= move.T1)
            {
                pos = move.To;
                yaw = move.YawTo;
                lift = move.LiftTo;   // a foot left in the air stays up until its next move
                continue;
            }
            if (t <= move.T0)
                break;

            double u = (t - move.T0) / (move.T1 - move.T0), s = Smooth(u);
            if (move.Orbit)
            {
                pos = move.Pivot + (move.From - move.Pivot).RotateY(move.Angle * s);
                yaw = move.YawFrom + move.Angle * s;
                lift = move.Lift * Math.Sin(Math.PI * u) + move.LiftFrom + (move.LiftTo - move.LiftFrom) * s;
            }
            else if (move.Air)
            {
                pos = Vec3.Lerp(move.From, move.To, u) + move.Open * Math.Sin(Math.PI * u);
                if (move.Beats > 0)
                {
                    // Beating: between the take-off and the landing the legs close crossed `Beats` times, evenly through
                    // the air, and open to their own sides between (to pass each other, and to be seen to beat).
                    int parts = move.Beats + 1, part = Math.Min(parts - 1, (int)(u * parts));
                    double within = u * parts - part;
                    // How far ahead the foot is at the key before this part of the air and at the one after it.
                    Vec3 Key(int k) => k <= 0 ? move.ForeFrom : k >= parts ? move.ForeTo : move.ForeTo * ((parts - k) % 2 == 1 ? -1 : 1);
                    var fore = Vec3.Lerp(Key(part), Key(part + 1), Smooth(within));
                    pos = Vec3.Lerp(move.From - move.ForeFrom, move.To - move.ForeTo, u) + fore + move.Open * Math.Abs(Math.Sin(Math.PI * parts * u));
                }
                yaw = move.YawFrom + (move.YawTo - move.YawFrom) * s;
                lift = move.AirHeight * 4 * u * (1 - u) + move.LiftFrom + (move.LiftTo - move.LiftFrom) * u;
                air = true;
                // Off the floor the foot points: the push off the toes leaves it pointed at once, and it comes back
                // under the leg only to land, toes first (DESIGN.md 90: it hung level through the air). The body has
                // risen onto the toes to leave the floor, so the ankle is higher by what the pointed foot reaches down:
                // the height of the jump is how far the toes clear the floor (trial 28: a 5 cm skip never left it).
                if (move.AirHeight > 1e-6)
                {
                    pitch = AirPitch(u, move.AirHeight);
                    lift += OntoTheToes(pitch);
                }
            }
            else
            {
                pos = Vec3.Lerp(move.From, move.To, s) + move.Open * Math.Sin(Math.PI * s);
                yaw = move.YawFrom + (move.YawTo - move.YawFrom) * s;
                // The foot comes up early in the step and goes on low to land, as a leg swings: the heel has risen
                // and the weight has gone over before the step begins, so the toes leave the floor at once (DESIGN.md 103.
                // Even, the ankle rose slower than the toes pointed down, and the toes stayed on the floor a third of the step).
                double w = Math.Pow(u, SwingEarly);
                // Highest a third of the way, and low again as the foot passes under the body: it goes on forward
                // just over the floor and the leg straightens before it lands (DESIGN.md 106. Even, the foot was still high
                // passing under the hips, and the knee bent most there and straightened in the last frame).
                double high = Math.Sin(Math.PI * Math.Pow(u, LiftEarly));
                lift = move.Lift * high * high * high + move.LiftFrom + (move.LiftTo - move.LiftFrom) * s;
                // A step forward rolls through the foot: it leaves heel first, toes last, and
                // lands on the heel with the toes up. A step back does the reverse.
                // Leaving, the toes point down only a little: the heel rose before the step (RollShare), and pointed further
                // the toes would hold the floor while the ankle rose (DESIGN.md 103).
                pitch = -move.Along * (w < 0.5 ? 0.3 : 0.5) * Math.Sin(2 * Math.PI * w);
            }
            break;
        }
    }

    /// <summary>How far a foot about to step may rise onto its toes for its leg to reach, radians (the heel 11 cm up).</summary>
    private const double RollMost = 0.75;

    /// <summary>
    /// An unwritten arm's swing while walking (DESIGN.md 101): radians per metre the other foot is ahead of the
    /// pelvis, the most either way, and the degrees the elbow bends further at the front of the swing.
    /// </summary>
    private const double SwingPerMetre = 1.2, SwingMost = 0.4, SwingElbow = 20;

    /// <summary>
    /// How far back of hanging the swing of an arm is centred, radians, and over how long either side the stride
    /// it follows is taken, seconds (DESIGN.md 106).
    /// </summary>
    private const double SwingBack = 0.12, ArmLag = 0.1;

    /// <summary>Half the stride between the feet along <paramref name="fwd"/> at <paramref name="t"/>: how far the right foot is ahead of the middle of the two.</summary>
    private double HalfStride(double t, Vec3 fwd)
    {
        FootAt(_leftMoves, _leftStart, _leftYawStart, t, out var l, out _, out _, out _, out _);
        FootAt(_rightMoves, _rightStart, _rightYawStart, t, out var r, out _, out _, out _, out _);
        return 0.5 * (r - l).Dot(fwd);
    }

    /// <summary>
    /// Unwritten hips and shoulders turning while walking (DESIGN.md 102): radians per metre the left foot is
    /// ahead of the right. A stride of 0.6 m turns the hips 4° with the leg in front and the shoulders 3° the other way.
    /// </summary>
    private const double HipsPerMetre = 0.12, ShouldersPerMetre = 0.09;
    /// <summary>
    /// How far the toes are below the ankle in a level foot: a foot lifted level has its toes as far above the floor
    /// as its ankle has risen (it was 0.05, and a foot that began to lift flicked its toes up 1 cm and down again. DESIGN.md 103).
    /// </summary>
    private const double ToeBelowAnkle = Rig.AnkleHeight - FloorToe;

    /// <summary>
    /// The least angle at the ankle, in degrees, between the shin (to the knee) and the foot (to the toes) of a foot off
    /// the floor. Standing it is 109° (the toes are below the ankle); 100° is the toes pulled up some 9°.
    /// </summary>
    private const double LeastAnkle = 100;

    /// <summary>The toe of a foot off the floor, turned down about its ankle as far as the ankle needs to open to <see cref="LeastAnkle"/>; not below the floor.</summary>
    private static Vec3 AnkleKept(Vec3 knee, Vec3 ankle, Vec3 toe)
    {
        var shin = knee - ankle;
        var foot = toe - ankle;
        if (shin.Length < 1e-9 || foot.Length < 1e-9)
            return toe;
        double angle = Math.Acos(Math.Clamp(shin.Normalized().Dot(foot.Normalized()), -1, 1));
        double least = LeastAnkle * Math.PI / 180;
        if (angle >= least)
            return toe;
        var axis = shin.Cross(foot);
        if (axis.Length < 1e-9)
            return toe;
        axis = axis.Normalized();
        // Turned about the line across the ankle, away from the shin (Rodrigues).
        double turn = least - angle, cos = Math.Cos(turn), sin = Math.Sin(turn);
        var turned = foot * cos + axis.Cross(foot) * sin + axis * (axis.Dot(foot) * (1 - cos));
        var kept = ankle + turned;
        return kept.Y < FloorToe ? new Vec3(kept.X, FloorToe, kept.Z) : kept;
    }

    /// <summary>How early in a step on the floor the foot comes up: the step's time is raised to this power (1 is even).</summary>
    private const double SwingEarly = 0.7;

    /// <summary>How early in a step on the floor the foot is highest: its time to this power is half-way at the top (a third of the step).</summary>
    private const double LiftEarly = 0.55;

    /// <summary>How long before a step its foot may begin to rise onto its toes, seconds.</summary>
    private const double RollAhead = 0.3;

    /// <summary>
    /// How far a foot may rise onto its toes at <paramref name="t"/>, 0..1: as the body goes on over the
    /// other foot, the leg behind stays long by lifting its heel instead of pulling the hips down (DESIGN.md 100).
    /// From a little before a step on the floor until it is half-way; not a slide, not a foot in the air or turning.
    /// </summary>
    private double RollShare(List<FootMove> moves, double t)
    {
        foreach (var move in moves)
        {
            if (t >= move.T1)
                continue;
            if (move.Orbit || move.Air || move.Lift <= 0 || move.LiftFrom > 0)
                return 0;
            // (t is in beats. It was divided by the seconds as they were, so the heel had 0.18 s at tempo 100. DESIGN.md 105.)
            if (t <= move.T0)
                return Smooth(Math.Clamp(1 - (move.T0 - t) / (RollAhead * PerSecond(t)), 0, 1));
            double u = (t - move.T0) / (move.T1 - move.T0);
            return 1 - Smooth(Math.Clamp((u - 0.4) / 0.2, 0, 1));
        }
        return 0;
    }

    /// <summary>
    /// How far the standing leg straightens out of soft knees at <paramref name="t"/>, 0..1 (DESIGN.md 107): the body
    /// goes up over the standing foot as the other foot passes it, most half-way through a step on the floor.
    /// </summary>
    private double Vault(double t)
    {
        double most = 0;
        for (int side = 0; side < 2; side++)
            foreach (var move in side == 0 ? _leftMoves : _rightMoves)
            {
                if (t < move.T0 || t >= move.T1)
                    continue;
                if (move.Orbit || move.Air || move.Lift <= 0 || move.LiftFrom > 0)
                    break;
                double s = Math.Sin(Math.PI * (t - move.T0) / (move.T1 - move.T0));
                most = Math.Max(most, s * s);
                break;
            }
        return most;
    }

    /// <summary>How far past the reach the heel goes up as a foot pushes off, radians, and from how long before its step (seconds).</summary>
    private const double PushMore = 0.4, PushAhead = 0.45;

    /// <summary>
    /// How much a foot is pushing off at <paramref name="t"/>, 0..1 (DESIGN.md 105): rising over the last moments before its step on
    /// the floor, and gone as the step is a third of the way. The same steps as <see cref="RollShare"/>.
    /// </summary>
    private double PushShare(List<FootMove> moves, double t)
    {
        foreach (var move in moves)
        {
            if (t >= move.T1)
                continue;
            if (move.Orbit || move.Air || move.Lift <= 0 || move.LiftFrom > 0)
                return 0;
            // A step near the start pushes off only as much as it has had time to since the start: the body stood
            // still before it, and the first frame is the stance as written (DESIGN.md 106. Its heel was up at the
            // first frame, and `check` measured a walk from where that foot landed).
            // (A loop has the end of its last time round before it.)
            double ahead = PushAhead * PerSecond(t), had = _loop ? ahead : Math.Min(ahead, move.T0);
            if (had <= 1e-9)
                return 0;
            double ready = had / ahead;
            if (t <= move.T0)
                return ready * Smooth(Math.Clamp(1 - (move.T0 - t) / had, 0, 1));
            double u = (t - move.T0) / (move.T1 - move.T0);
            return ready * (1 - Smooth(Math.Clamp((u - 0.1) / 0.25, 0, 1)));
        }
        return 0;
    }

    /// <summary>Whether the hip has gone on past a foot the way it points (a foot behind rises onto its toes; one ahead or aside does not).</summary>
    private static bool Behind(Vec3 hip, Vec3 foot, Vec3 fwd) => (hip.X - foot.X) * fwd.X + (hip.Z - foot.Z) * fwd.Z > 0.05;

    /// <summary>Where a foot's toes are with its ankle over <paramref name="floor"/>, <paramref name="lift"/> up and pitched by <paramref name="pitch"/> (a step's roll), as the leg draws it.</summary>
    private static Vec3 ToeOf(Vec3 floor, Vec3 fwd, double lift, double pitch)
    {
        double ankle = Rig.AnkleHeight + lift;
        var toe = new Vec3(floor.X, 0, floor.Z) + fwd * (Rig.FootLength * Math.Cos(pitch));
        return new Vec3(toe.X, lift > 0.005 ? Math.Max(FloorToe, ankle - ToeBelowAnkle + Rig.FootLength * Math.Sin(pitch)) : FloorToe, toe.Z);
    }

    /// <summary>
    /// The ankle of a foot (its ankle over <paramref name="floor"/>, <paramref name="lift"/> up, pitched by <paramref name="pitch"/>)
    /// turned on by <paramref name="angle"/> about its toes, the heel going up. At 0 it is where the step has it.
    /// </summary>
    private static Vec3 RolledAnkle(Vec3 floor, Vec3 fwd, double angle, double lift = 0, double pitch = 0)
    {
        var toe = ToeOf(floor, fwd, lift, pitch);
        var v = new Vec3(floor.X, Rig.AnkleHeight + lift, floor.Z) - toe;
        double along = v.X * fwd.X + v.Z * fwd.Z;
        var aside = new Vec3(v.X - fwd.X * along, 0, v.Z - fwd.Z * along);
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        return toe + aside + fwd * (along * cos + v.Y * sin) + Vec3.Up * (-along * sin + v.Y * cos);
    }

    /// <summary>How far a foot in the air points, radians (about 35°: the toe 9 cm further below the ankle than standing).</summary>
    private const double AirPoint = 0.6;

    /// <summary>The foot about its ankle a part <paramref name="u"/> of the way through the air: pointed soon after the take-off, back to land.</summary>
    private static double AirPitch(double u, double height) =>
        -AirPoint * Math.Clamp(height / 0.12, 0.4, 1) * Smooth(Math.Min(1, u / 0.35)) * Smooth(Math.Min(1, (1 - u) / 0.4));

    /// <summary>How much higher the ankle is when the foot points so far down (<paramref name="pitch"/>, negative) with its toe where it was.</summary>
    private static double OntoTheToes(double pitch) => Rig.FootLength * Math.Sin(Math.Max(0, -pitch));

    /// <summary>How far apart two ankles pass at the least, metres: a foot's width and a little.</summary>
    private const double AnkleClearance = 0.09;
    /// <summary>How near the standing ankle both ends of a leg's way must be for it to go round it, metres.</summary>
    private const double NearTheStandingFoot = 0.25;

    /// <summary>
    /// A leg's ankle on its way between the floor (<paramref name="floor"/>, at 0) and a shape
    /// (<paramref name="shape"/>, at 1), seen from above as turning about the standing ankle: the
    /// angle the shorter way round, the distance from one end's to the other's. The height is the
    /// swing's. Only for a way whose two ends are both by the standing foot (writing trial 24,
    /// DESIGN.md 85: from a coupé behind into fifth the foot went through the standing ankle).
    /// </summary>
    private static Vec3 RoundTheStandingFoot(Vec3 swung, Vec3 floor, Vec3 shape, Vec3 standing, double gesture)
    {
        double fx = floor.X - standing.X, fz = floor.Z - standing.Z, sx = shape.X - standing.X, sz = shape.Z - standing.Z;
        double rf = Math.Sqrt(fx * fx + fz * fz), rs = Math.Sqrt(sx * sx + sz * sz);
        if (rf > NearTheStandingFoot || rs > NearTheStandingFoot || rf < 0.01 || rs < 0.01)
            return swung;
        double af = Math.Atan2(fz, fx), turn = Math.Atan2(sz, sx) - af;
        turn = Math.IEEERemainder(turn, 2 * Math.PI);
        double angle = af + turn * gesture, r = rf + (rs - rf) * gesture;
        return new Vec3(standing.X + r * Math.Cos(angle), swung.Y, standing.Z + r * Math.Sin(angle));
    }

    /// <summary>
    /// The bow a foot's way on the floor takes so as not to run through the standing foot: closing
    /// from behind into fifth in front, or from a coupé behind to fifth behind, the straight line
    /// goes through the standing ankle (writing trials 23 and 24, DESIGN.md 85). Nothing for a way
    /// that passes clear of it, or that only begins or ends near it (fifth itself is close).
    /// The bow goes to the side the standing foot is not on, or outward when it is on the line.
    /// </summary>
    private static Vec3 GoRound(Vec3 from, Vec3 to, Vec3 standing, Vec3 outward)
    {
        Vec3 Flat(Vec3 v) => new(v.X, 0, v.Z);
        Vec3 a = Flat(from), b = Flat(to), p = Flat(standing), way = b - a;
        double length2 = way.Dot(way);
        if (length2 < 1e-6)
            return default;
        double u = Math.Clamp((p - a).Dot(way) / length2, 0, 1);
        if (u < 0.15 || u > 0.85)
            return default;
        var nearest = a + way * u;
        var aside = nearest - p;
        double apart = aside.Length;
        if (apart >= AnkleClearance)
            return default;
        var across = new Vec3(-way.Z, 0, way.X).Normalized();
        var away = apart > 0.01 ? (aside.Dot(across) >= 0 ? across : across * -1) : (outward.Dot(across) >= 0 ? across : across * -1);
        // The bow is a half sine over the way: at the nearest point it has grown to sin(π u) of itself.
        return away * Math.Min(0.15, (AnkleClearance - apart) / Math.Sin(Math.PI * u));
    }

    /// <summary>When the leg's word that takes it back to the floor (a `skip`, a `down`) at <paramref name="t"/> ends; null if it is not on one.</summary>
    private static double? FadeEnd(List<Seg> row, double t)
    {
        foreach (var seg in row)
        {
            if (t >= seg.T0 && t < seg.T1)
                return seg.Kind == SegKinds.Release || IsDown(seg) ? seg.T1 : null;
        }
        return null;
    }

    private static bool IsDown(Seg seg) => seg.Dir is { } d && d[1] < -0.95;

    /// <summary>How far a limb reaches, root to end. A straight one a hair short of its length, so the joint still knows which way it bends.</summary>
    private static double Reach(Seg seg, double upper, double lower, double straight) =>
        (seg.Bend is double bend && bend > 0 ? Math.Min(straight, Rig.BentShare(upper, lower, bend)) : straight) * (upper + lower);

    /// <summary>
    /// A free leg: how far it is off the floor (0..1), where its ankle is from the hip, and which way
    /// the knee is sent where the text says so (`@knee(...)`; null: the way its foot points, read at
    /// the moment). A toe sent to the other leg (`otherKnee`, `otherAnkle`) is put there by `place`.
    /// Which way the knee points is decided at the poses the text names and carried between them
    /// with the leg, as an elbow's is.
    /// </summary>
    /// <param name="below">Off the feet (DESIGN.md 128): the way a leg lies by itself, on from the hips; null on the feet, where a leg swings under the hip.</param>
    private static LegPose LegShape(List<Seg> targets, double t, Vec3 left, Vec3 fwd, ToePlace place, Vec3 kneePole, (Vec3 Left, Vec3 Up, Vec3 Fwd)? torso = null, Vec3? below = null)
    {
        var ops = new LegShapeOf(left, fwd, place, kneePole, torso, below);
        return Chain<LegPose, LegShapeOf>(targets, t, ref ops);
    }

    private readonly struct LegShapeOf(Vec3 left, Vec3 fwd, ToePlace place, Vec3 kneePole, (Vec3 Left, Vec3 Up, Vec3 Fwd)? torso, Vec3? below = null) : IChain<LegPose>
    {
        public LegPose Target(Seg? seg)
        {
            // The room's frame, or with `.body` the torso's.
            var (l, u, f) = seg is { Body: true } && torso is { } body ? body : (left, Vec3.Up, fwd);
            Vec3 offset;
            if (seg is { Kind: SegKinds.Anchor } or { Floor: true })
                offset = place.At(seg);
            else if (seg is null || IsDown(seg) && !seg.Body || seg.Dir is not { } d)
                return default;
            else
                offset = (l * d[0] + u * d[1] + f * d[2]) * Reach(seg, Rig.Thigh, Rig.Shin, Rig.StraightLeg);
            Vec3? bend = seg.Pole is { } q ? Across(l * q[0] + u * q[1] + f * q[2], offset.Normalized()) : null;
            // (A toe sent to a place is pointed there; else as the word says: `pointed` 1, `flexed` -1.)
            return new LegPose(1, offset, bend, seg.Kind == SegKinds.Anchor || seg.Floor ? 1 : seg.Point ?? 0);
        }

        public LegPose Blend(LegPose a, LegPose b, double e)
        {
            double weight = a.Weight + (b.Weight - a.Weight) * e;
            double point = a.Point + (b.Point - a.Point) * e;
            // Coming off the floor, or going back to it, the leg keeps the one shape it has.
            if (a.Weight < 1e-6)
                return b with { Weight = weight, Point = point };
            if (b.Weight < 1e-6)
                return a with { Weight = weight, Point = point };
            var offset = below is { } lies ? SwingFree(a.Offset, b.Offset, e, lies) : LegSwing(a.Offset, b.Offset, e);
            if (a.Bend is null && b.Bend is null)
                return new LegPose(weight, offset, null, point);
            var axis = offset.Normalized();
            var pole = kneePole;
            Vec3 Own(Vec3? bend, Vec3 at) => bend ?? Across(pole, at.Normalized());
            Vec3? from = Carry(Own(a.Bend, a.Offset), a.Offset.Normalized(), axis), to = Carry(Own(b.Bend, b.Offset), b.Offset.Normalized(), axis);
            var between = from is null || to is null ? from ?? to ?? kneePole : Vec3.Slerp(from.Value, to.Value, e);
            return new LegPose(weight, offset, Across(between, axis), point);
        }

        public bool Measures => true;
        public double Distance(LegPose a, LegPose b) => Dist(a.Offset, b.Offset) + Math.Abs(b.Weight - a.Weight);
        // (A leg's way has turns of its own — under the hip, off the floor and back: it keeps them.)
        public bool Curves => false;
        public Vec3 Place(LegPose at) => default;
        public LegPose Moved(LegPose at, Vec3 by) => at;
    }

    /// <summary>
    /// A free leg at a moment: how far it is off the floor (0..1), where its ankle is from the hip,
    /// which way the knee is sent (null: where the foot points), and how far the foot is pointed on
    /// along the shin (1 for a toe sent to the other leg) rather than lying along the way it faces.
    /// </summary>
    private readonly record struct LegPose(double Weight, Vec3 Offset, Vec3? Bend, double Point);

    /// <summary>Where a toe sent to the other leg is, before that leg is solved: only to say the leg is off the floor.</summary>
    /// <summary>How high a toe on the floor is drawn, metres (the toe joint above the sole).</summary>
    private const double FloorToe = 0.02;

    private static Vec3 SomewhereBelow(Seg seg) => -Vec3.Up * (Rig.Leg * 0.6);

    private double Clamp(double t) => _loop ? t : Math.Clamp(t, 0, _length);

    /// <summary>How far each leg is turned out in its socket, radians (negative: in).</summary>
    private double TurnoutAt(double t) => Chain(_turnout, t, seg => (seg?.TurnDeg ?? 0) * Math.PI / 180, (a, b, e) => a + (b - a) * e, Dist);

    /// <summary>
    /// How far apart the ankles stand when the feet close: standing width with the legs parallel,
    /// the heels together (<see cref="Rig.HeelsTogether"/>) with them turned out all the way, as a
    /// dancer's first position.
    /// </summary>
    private double ClosedWidth(double t)
    {
        // (The width a row begins at: standing width, the heels together as far as it is turned out.)
        double turnout = Math.Max(0, TurnoutAt(t));
        return Rig.Stance - (Rig.Stance - Rig.HeelsTogether) * Math.Sin(turnout);
    }

    /// <summary>How far apart the ankles are when the feet close touching (`together`): side by side, the heels together as far as the legs are turned out.</summary>
    private double TouchWidth(double t)
    {
        double turnout = Math.Max(0, TurnoutAt(t));
        return Rig.Together - (Rig.Together - Rig.HeelsTogether) * Math.Sin(turnout);
    }

    private CoreState Core(double t)
    {
        var c = new CoreState { Yaw = YawAt(t) };
        c.Fwd = Vec3.Forward(c.Yaw);
        c.Left = Vec3.Left(c.Yaw);
        FootAt(_leftMoves, _leftStart, _leftYawStart, t, out c.LPos, out c.LYaw, out c.LLift, out c.LAir, out c.LPitch);
        FootAt(_rightMoves, _rightStart, _rightYawStart, t, out c.RPos, out c.RYaw, out c.RLift, out c.RAir, out c.RPitch);
        // A leg turned in its socket turns its foot about the heel: the left one to the left.
        double turnout = TurnoutAt(t);
        c.LYaw += turnout;
        c.RYaw -= turnout;
        c.GwL = LegShape(_leftLeg, t, c.Left, c.Fwd, ToePlace.Below, Vec3.Up).Weight;
        c.GwR = LegShape(_rightLeg, t, c.Left, c.Fwd, ToePlace.Below, Vec3.Up).Weight;
        c.LRoll = RollShare(_leftMoves, t) * (1 - c.GwL);
        c.RRoll = RollShare(_rightMoves, t) * (1 - c.GwR);
        c.Float = _float.Eval(t);
        (c.Sit, c.Seat) = SitAt(t);

        // The weight goes over the standing foot as far as the other leg is off the floor
        // (a body that hangs in the air has no weight to shift).
        var p = new Vec3(_weightX.Eval(t), 0, _weightZ.Eval(t));
        // Standing still on both feet, the weight drifts from one to the other and back (DESIGN.md 94).
        double still = _alive && c.Float < 0.01 && !c.LAir && !c.RAir ? FeetStill(t) * (1 - c.GwL) * (1 - c.GwR) : 0;
        // On a seat the weight is on the seat: it does not drift from foot to foot.
        if (c.Sit > 0)
            still *= 1 - c.Sit;
        double drift = Wave(t, _sway) * still;
        if (still > 0)
        {
            var across = c.LPos - c.RPos;
            double apart = across.Length;
            // As far as a third of the way to each foot, and no more than 5 cm.
            if (apart > 1e-6)
                p += across * (Math.Min(0.05, apart / 3) * drift / apart);
        }
        // Mills' Mess: the body sways from the feet as well as at the waist (the user: the legs too, a little from the
        // floor): the pelvis goes over to the side the back leans to, the legs leaning from the ankles.
        if (Juggling is { } juggler && juggler.LegLean(Seconds(t)) is var legSway && legSway != 0)
            p += c.Left * (legSway * MillsLegSway);
        if (c.Float < 0.01)
        {
            if (c.GwL > 0)
                p = Vec3.Lerp(p, c.RPos, 0.85 * c.GwL);
            if (c.GwR > 0)
                p = Vec3.Lerp(p, c.LPos, 0.85 * c.GwR);
        }

        // (A body that leaves its feet reads the same row as a rotation too (TipOf), which has no curve: the two stay one way.)
        var torso = Direction(_torso, t, Vec3.Up, new Vec3(0, 0, 1), !LeavesTheFeet);
        if (_alive && _torso.Count == 0)
        {
            // An unwritten torso breathes (a degree each way), goes a little back and up as the arms rise or
            // reach forward, leans away from the one arm raised, and over the foot the weight drifts to.
            var (upL, fwdL) = ArmRaise(_leftArm, t);
            var (upR, fwdR) = ArmRaise(_rightArm, t);
            double back = 0.05 * (upL + upR) / 2 + 0.03 * (fwdL + fwdR) / 2;
            double sideways = 0.05 * (upR - upL) + 0.02 * drift;
            torso = new Vec3(sideways, 1, 0.02 * Wave(t, _breath) - back).Normalized();
        }
        else if (_alive && !LeavesTheFeet)
        {
            // A written torso is not frozen either where it holds (DESIGN.md 153: `torso { up:16 }` stood like a post): it
            // breathes, and goes with the arms and the weight, by WrittenLife of the unwritten one's, on top of its words.
            var (upL, fwdL) = ArmRaise(_leftArm, t);
            var (upR, fwdR) = ArmRaise(_rightArm, t);
            double back = 0.05 * (upL + upR) / 2 + 0.03 * (fwdL + fwdR) / 2;
            double sideways = 0.05 * (upR - upL) + 0.02 * drift;
            var by = new Vec3(sideways, 0, 0.02 * Wave(t, _breath) - back) * WrittenLife;
            torso = (torso + by).Normalized();
        }
        // Mills' Mess: the back sways at the waist to the side of the arm that crosses below, the shoulder of the one above
        // up, so the two have room (DESIGN.md 118.12). Where the torso's row says nothing; after the unwritten torso's own
        // sway, which set it afresh and had undone this.
        if (_torso.Count == 0 && Juggling is { } swaying && swaying.SideLean(Seconds(t)) is var sway && sway != 0)
            torso = new Vec3(torso.X + sway, torso.Y, torso.Z).Normalized();
        // Down to a seat and up from it, the torso leans forward over the feet, most half-way (DESIGN.md 121): on top of
        // what its row says, as a jump bends the knees whatever the height row says.
        if (c.Sit > 0 && c.Sit < 1)
        {
            double over = SitLean * Math.PI / 180 * Math.Sin(Math.PI * c.Sit), overCos = Math.Cos(over), overSin = Math.Sin(over);
            torso = new Vec3(torso.X, torso.Y * overCos - torso.Z * overSin, torso.Z * overCos + torso.Y * overSin);
        }
        c.TorsoUp = (c.Left * torso.X + Vec3.Up * torso.Y + c.Fwd * torso.Z).Normalized();
        c.Round = Chain(_torso, t, seg => seg is { Round: true } ? 1.0 : 0.0, (a, b, e) => a + (b - a) * e, Dist);
        c.Shoulders = Chain(_shoulders, t, seg => (seg?.TurnDeg ?? 0) * Math.PI / 180, (a, b, e) => a + (b - a) * e, Dist);
        // The hips turn over the feet: the sockets go round the pelvis, the feet stay, and the knees follow.
        c.Hips = Chain(_hips, t, seg => (seg?.TurnDeg ?? 0) * Math.PI / 180, (a, b, e) => a + (b - a) * e, Dist);
        // Walking, unwritten hips go round with the leg in front (its hip forward) and unwritten shoulders the
        // other way, with the arms that swing against the legs (DESIGN.md 102). Only as much as the feet move.
        double stride = 0;
        if (_alive && (_hips.Count == 0 || _shoulders.Count == 0))
            stride = Math.Clamp((c.LPos - c.RPos).Dot(c.Fwd), -0.8, 0.8) * (1 - FeetStill(t));
        if (_shoulders.Count == 0)
            c.Shoulders += ShouldersPerMetre * stride;
        // Mills' Mess: the shoulders go with the arm that crosses (DESIGN.md 118.12).
        if (_shoulders.Count == 0 && Juggling is { } juggled)
            c.Shoulders += juggled.ShoulderTurn(Seconds(t));
        // Unwritten hips turn a little with the drift of the weight, toward the leg that takes it (3.4°).
        if (_alive && _hips.Count == 0)
            c.Hips -= 0.06 * drift + HipsPerMetre * stride;
        // Juggling behind the back: the hips go round with the shoulders (DESIGN.md 118.38).
        if (_hips.Count == 0 && Juggling is { } juggledHips)
            c.Hips += juggledHips.HipTurn(Seconds(t));
        c.HipLeft = c.Left * Math.Cos(c.Hips) - c.Fwd * Math.Sin(c.Hips);
        c.HipFwd = c.Fwd * Math.Cos(c.Hips) + c.Left * Math.Sin(c.Hips);
        // A leaning torso is balanced by the hips going the other way. Sideways only as far as it costs the
        // legs that stand next to no height: over crossed feet (a fifth) the hips going aside take one
        // hip away from its foot, the pelvis comes down to that leg's reach, and the other knee bent 23° in a
        // side bend written on straight legs (writing trial 22). A real body tilts its pelvis there; this one
        // keeps the hip sockets level, so it keeps the hips over the feet instead.
        bool freeL = c.LAir || c.GwL > 0.05, freeR = c.RAir || c.GwR > 0.05;
        // (Not on a seat: the seat holds the hips where they are.)
        var lean = new Vec3(c.TorsoUp.X, 0, c.TorsoUp.Z) * (0.18 * (1 - c.Sit));
        var aside = c.Left * lean.Dot(c.Left);
        p -= lean - aside;
        if (aside.Length > 1e-6 && !freeL && !freeR)
        {
            double full = Rig.Leg * Rig.StraightLeg;
            double StandOver(Vec3 q) => Math.Min(Cap(q + c.HipLeft * Rig.HipHalf, c.LPos, false, 0, full), Cap(q - c.HipLeft * Rig.HipHalf, c.RPos, false, 0, full));
            // A knee is quick to show what a leg has to spare: 0.5 mm is 4°, 3 mm already 10°.
            const double spare = 0.0005;
            double before = StandOver(p);
            double share = 1;
            if (StandOver(p - aside) < before - spare)
            {
                double lo = 0, hi = 1;
                for (int i = 0; i < 14; i++)
                {
                    double mid = (lo + hi) / 2;
                    if (StandOver(p - aside * mid) < before - spare)
                        hi = mid;
                    else
                        lo = mid;
                }
                share = lo;
            }
            aside *= share;
        }
        p -= aside;
        c.P = p;
        // Sitting, the hips are behind the feet as far as the thighs reach back from the knees, which stand over the
        // ankles; on the way they go there evenly, back as they go down (TrunkAt). What follows is how the body
        // stands, from where it stands (p): that is the other end of the way.
        if (c.Sit > 0)
            c.P = Vec3.Lerp(p, (c.LPos + c.RPos) * 0.5 - c.Fwd * Rig.SeatBack(c.Seat), c.Sit);

        // The height is a row of its own, read like a gesture: it can be taken over half-way.
        double level = Chain(_height, t, seg => seg?.Level ?? 0, (a, b, e) => a + (b - a) * e, Dist);
        c.Raise = Math.Max(0, level) * Rig.HighRise;
        double reach = Rig.Leg * Rig.StraightLeg;
        double top = Rig.AnkleHeight + reach + c.Raise;
        // `mid` stands on soft knees, `straight` and `high` on straight legs; `low` is measured from straight.
        double soft = Chain(_height, t, seg => seg is { Straight: true } ? 0.0 : 1.0, (a, b, e) => a + (b - a) * e, Dist);
        double softDrop = soft * (1 - Vault(t)) * Rig.Leg * (Rig.StraightLeg - Rig.BentShare(Rig.Thigh, Rig.Shin, Rig.SoftKnee));

        // The pelvis is as high as it can be with both planted feet still in reach.
        double Cap(Vec3 hip, Vec3 foot, bool free, double raise, double reach, double yaw = 0, double roll = 0, double lift = 0, double pitch = 0)
        {
            if (free)
                return double.MaxValue;
            double distance = (new Vec3(hip.X, 0, hip.Z) - new Vec3(foot.X, 0, foot.Z)).Length;
            double flat = Rig.AnkleHeight + raise + Math.Sqrt(Math.Max(0.04, reach * reach - distance * distance));
            if (roll <= 0 || raise > 1e-6 || !Behind(hip, foot, Vec3.Forward(yaw)))
                return flat;
            // A foot about to step may rise onto its toes: the hips can be as high as the leg reaches to its ankle then.
            var rolled = RolledAnkle(foot, Vec3.Forward(yaw), RollMost * roll, lift, pitch);
            double far = (new Vec3(hip.X, 0, hip.Z) - new Vec3(rolled.X, 0, rolled.Z)).Length;
            return Math.Max(flat, rolled.Y + raise + Math.Sqrt(Math.Max(0.04, reach * reach - far * far)));
        }

        double stand = Math.Min(top, Math.Min(Cap(p + c.HipLeft * Rig.HipHalf, c.LPos, freeL, c.Raise, reach, c.LYaw, c.LRoll, c.LLift, c.LPitch),
                                              Cap(p - c.HipLeft * Rig.HipHalf, c.RPos, freeR, c.Raise, reach, c.RYaw, c.RRoll, c.RLift, c.RPitch)));
        // How far the feet hold the hips under the top (a stance, a stride): this has corners where a
        // foot lands, and only this is smoothed (TrunkAt). The height row is smooth already, and is
        // measured down from where the dancer stands: `low` is bent knees, not a squat, the hips
        // 16 cm lower (a deep crouch is `low(40cm)`), and `low(12cm)` is 12 cm below standing straight in the same place.
        c.Drop = Math.Max(softDrop, Rig.LowDrop * Math.Max(0, -level));
        c.Deficit = stand - top;
        // The weight carried off the middle of two planted feet (a shift, a lunge, DESIGN.md 87): the far leg
        // straightens out of the bend the height row has it in before the hips must go lower. `low(15cm)` over
        // the right foot is 15 cm down with the left leg straight, not 15 cm and the shift's sink again.
        if (!freeL && !freeR && c.Drop > 0)
        {
            var q = (c.LPos + c.RPos) * 0.5;
            double standMid = Math.Min(top, Math.Min(Cap(q + c.HipLeft * Rig.HipHalf, c.LPos, false, c.Raise, reach),
                                                     Cap(q - c.HipLeft * Rig.HipHalf, c.RPos, false, c.Raise, reach)));
            if (stand < standMid)
                c.Deficit += Math.Min(c.Drop, standMid - stand);
        }
        c.WantY = top - c.Drop;
        // The most the legs reach at all: the smoothed height may not go over it, or a planted foot would come up.
        c.CeilingY = Math.Min(Cap(p + c.HipLeft * Rig.HipHalf, c.LPos, freeL, c.Raise, (Rig.Leg - 2e-4), c.LYaw, c.LRoll, c.LLift, c.LPitch),
                              Cap(p - c.HipLeft * Rig.HipHalf, c.RPos, freeR, c.Raise, (Rig.Leg - 2e-4), c.RYaw, c.RRoll, c.RLift, c.RPitch));
        return c;
    }

    /// <summary>
    /// What a jump does to the height of the hips at a moment, on top of the height row. `drop` is how far
    /// the row stands below standing straight (a plié, soft knees): the bend and the give are measured from
    /// standing straight, so a plié already stood in is part of them, and the legs are straight from the
    /// take-off to the landing (DESIGN.md 84.5: a plié written before a jump was a second bend under it).
    /// </summary>
    /// <summary>A landing's give and the next jump's bend are one when no more than this many seconds stand between them.</summary>
    private const double JoinGap = 0.15;
    private double PerSecond(double t) => TempoMap.BpmAt(_tempos, Math.Max(0, t)) / 60;

    private double JumpOffset(double t, double drop)
    {
        static double Smooth(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);
        for (int i = 0; i < _jumps.Count; i++)
        {
            var jump = _jumps[i];
            // Jump after jump (jumping jacks, a skip of a rope): the give of one landing is the bend of the next
            // take-off, one going down and up between them. Two (the give, back up, the bend) shook the knees
            // twice in a quarter of a second (DESIGN.md 90).
            if (i + 1 < _jumps.Count && _jumps[i + 1] is var next && next.T0 <= jump.T1 + 1e-9 + JoinGap * PerSecond(jump.T1)
                && t >= jump.Land && t < next.Up && next.Up > jump.Land + 1e-9)
            {
                double w = (t - jump.Land) / (next.Up - jump.Land);
                return drop - Math.Max(drop, Math.Max(jump.Give, next.Bend)) * Math.Sin(Math.PI * w);
            }
            if (i > 0 && _jumps[i - 1] is var last && jump.T0 <= last.T1 + 1e-9 + JoinGap * PerSecond(last.T1) && t >= last.Land && t < jump.Up)
                continue;
            if (t < jump.T0 || t > jump.T1)
                continue;
            if (t < jump.Up)
            {
                // Down to the bend (only what the plié does not give already), then up onto straight legs.
                double u = (t - jump.T0) / (jump.Up - jump.T0);
                return -Math.Max(0, jump.Bend - drop) * Math.Sin(Math.PI * u) + drop * Smooth(2 * u - 1);
            }
            if (t < jump.Land)
            {
                double u = (t - jump.Up) / (jump.Land - jump.Up);
                // Up onto the pointed toes, as the feet are (FootAt): the height is the toes' off the floor.
                return drop + jump.Height * 4 * u * (1 - u) + (jump.Height > 1e-6 ? OntoTheToes(AirPitch(u, jump.Height)) : 0);
            }
            // Straight legs touch, and give into the height row's plié, and as much more as the give is deeper.
            if (jump.T1 - jump.Land < 1e-9)
                return 0;
            double v = (t - jump.Land) / (jump.T1 - jump.Land);
            return drop * (1 - Smooth(v)) - Math.Max(0, jump.Give - drop) * Math.Sin(Math.PI * v);
        }
        return 0;
    }

    /// <summary>
    /// The pole that puts the elbow, on its circle round the line from the shoulder to the hand, as near `lateral` metres out
    /// from the shoulder along `outward` as it goes without going far round from where `natural` puts it: the least of
    /// (miss / MillsElbowSlack)² + (turn / MillsElbowTurn)². Put exactly there, the elbow went far up and forward and
    /// jumped from one side of the circle to the other.
    /// </summary>
    /// <summary>
    /// A pole as `want` across the arm (`along`, unit), but where `want` lies nearly along the arm, turned toward `fallback`
    /// across it (as much as less than half of `want` is left across the arm): taken alone, the little left swings the elbow
    /// round its circle at a slight change.
    /// </summary>
    private static Vec3 SteadyPole(Vec3 want, Vec3 along, Vec3 fallback)
    {
        var w = want.Normalized();
        var across = w - along * w.Dot(along);
        var back = fallback - along * fallback.Dot(along);
        double share = Math.Clamp(across.Length / 0.5, 0, 1);
        var steady = across * share + (back.Length > 1e-6 ? back.Normalized() : across) * (1 - share) * 0.5;
        return steady.Length > 1e-6 ? steady.Normalized() : w;
    }

    private static Vec3 ElbowOut(Vec3 shoulder, Vec3 hand, double length1, double length2, Vec3 outward, double lateral, Vec3 natural)
    {
        var toTarget = hand - shoulder;
        double distance = Math.Clamp(toTarget.Length, Math.Abs(length1 - length2) + 1e-3, length1 + length2 - 1e-4);
        var axis = toTarget.Normalized();
        double along = (length1 * length1 - length2 * length2 + distance * distance) / (2 * distance);
        double height = Math.Sqrt(Math.Max(0, length1 * length1 - along * along));
        var u = natural - axis * natural.Dot(axis);
        if (u.Length < 1e-6 || height < 1e-6)
            return natural;
        u = u.Normalized();
        var v = axis.Cross(u);
        // The elbow's way out: (centre - shoulder)·outward + height (u·outward cos θ + v·outward sin θ), θ = 0 the natural.
        double c0 = axis.Dot(outward) * along, a = height * u.Dot(outward), b = height * v.Dot(outward);
        double r = Math.Sqrt(a * a + b * b);
        if (r < 1e-6)
            return u;
        double Cost(double t)
        {
            double miss = (c0 + a * Math.Cos(t) + b * Math.Sin(t) - lateral) / MillsElbowSlack, turn = t / MillsElbowTurn;
            return miss * miss + turn * turn;
        }
        double best = double.MaxValue, theta = 0;
        for (int i = -180; i <= 180; i++)
        {
            double t = i * Math.PI / 180, cost = Cost(t);
            if (cost < best)
            {
                best = cost;
                theta = t;
            }
        }
        // Between the degrees, the bottom of the parabola through the best and its neighbours: on whole degrees the elbow
        // stepped a few millimetres from frame to frame (the user: it shook).
        theta = Refine(Cost, theta, Math.PI / 180);
        return u * Math.Cos(theta) + v * Math.Sin(theta);
    }

    /// <summary>The least of `cost` near `at`, found on a grid `step` wide: the bottom of the parabola through it and its neighbours.</summary>
    private static double Refine(Func<double, double> cost, double at, double step)
    {
        double l = cost(at - step), m = cost(at), r = cost(at + step), curve = l - 2 * m + r;
        return curve > 1e-12 ? at + step * Math.Clamp((l - r) / (2 * curve), -1, 1) : at;
    }

    /// <summary>Two bones from root toward target; the joint between them bends toward the pole.</summary>
    private static (Vec3 Mid, Vec3 End) TwoBone(Vec3 root, Vec3 target, double length1, double length2, Vec3 pole)
    {
        var toTarget = target - root;
        double distance = Math.Clamp(toTarget.Length, Math.Abs(length1 - length2) + 1e-3, length1 + length2 - 1e-4);
        var axis = toTarget.Normalized();
        double along = (length1 * length1 - length2 * length2 + distance * distance) / (2 * distance);
        double height = Math.Sqrt(Math.Max(0, length1 * length1 - along * along));
        var bend = pole - axis * pole.Dot(axis);
        if (bend.Length < 1e-6)
            bend = Math.Abs(axis.Y) < 0.9 ? Vec3.Up.Cross(axis) : new Vec3(1, 0, 0);
        return (root + axis * along + bend.Normalized() * height, root + axis * distance);
    }

    /// <summary>Whether the shoulders get where their row says at a moment (null) or how far they get (SH2010).</summary>
    public (double Reached, double Wanted, double Lean)? ShouldersShortAt(double t) => TrunkAt(Clamp(t)).Short;

    // ---- What is asked for again and again, kept (DESIGN.md 120). A clip is solved frame by frame, and at each
    // frame the trunk is asked for by the pose, by every dancer that looks at this one or reaches for it, and —
    // for the five frames the height is smoothed over — by the two frames either side: five times the work of
    // one. The beats of the frames are told here (SolvedAt) and what is found at one of them is kept.
    private double[]? _frameBeats;
    private CoreState[] _coreOf = [];
    private Trunk[] _trunkOf = [];
    private bool[] _coreHas = [], _trunkHas = [];
    private int _frameHint;

    /// <summary>The beats of the frames the clip is solved at, in order. After <see cref="Build"/>: nothing changes what a moment is from then on.</summary>
    public void SolvedAt(double[] beats)
    {
        _frameBeats = beats;
        _coreOf = new CoreState[beats.Length];
        _coreHas = new bool[beats.Length];
        _trunkOf = new Trunk[beats.Length];
        _trunkHas = new bool[beats.Length];
        _frameHint = 0;
        FollowFrames(beats.Length);
    }

    /// <summary>The frame at exactly this beat, or -1: a moment between frames, or before the frames were told.</summary>
    private int FrameOf(double t)
    {
        if (_frameBeats is not { } beats)
            return -1;
        int hint = _frameHint;
        if ((uint)hint < (uint)beats.Length && beats[hint] == t)
            return hint;
        if ((uint)(hint + 1) < (uint)beats.Length && beats[hint + 1] == t)
            return _frameHint = hint + 1;
        int found = Array.BinarySearch(beats, t);
        if (found < 0)
            return -1;
        return _frameHint = found;
    }

    private CoreState CoreOf(int frame)
    {
        if (!_coreHas[frame])
        {
            _coreOf[frame] = Core(_frameBeats![frame]);
            _coreHas[frame] = true;
        }
        return _coreOf[frame];
    }

    /// <summary>
    /// What the feet take off the height `frames` frames from a moment. From a frame, the frame that many on, as it
    /// was (or will be) found for itself, when it is that moment (a tempo that changes on the way puts the frames
    /// elsewhere: then, and between frames, the moment itself).
    /// </summary>
    private double DeficitNear(double t, int frame, int frames)
    {
        double near = Clamp(t + frames * _dt);
        if (frame >= 0)
        {
            int other = frame + frames;
            if ((uint)other < (uint)_frameBeats!.Length && _frameBeats[other] == near)
                return CoreOf(other).Deficit;
        }
        return Core(near).Deficit;
    }

    private Trunk TrunkAt(double t)
    {
        int frame = FrameOf(t);
        if (frame < 0)
            return TrunkAt(t, -1);
        if (!_trunkHas[frame])
        {
            _trunkOf[frame] = TrunkAt(t, frame);
            _trunkHas[frame] = true;
        }
        return _trunkOf[frame];
    }

    private Trunk TrunkAt(double t, int frame)
    {
        var c = frame >= 0 ? CoreOf(frame) : Core(t);

        // Smooth over five frames what the feet take off the height: the reach limit has corners where
        // a foot lands. The height row itself is not smoothed again, so it starts and arrives on its beats.
        double y = c.WantY + (DeficitNear(t, frame, -2) + DeficitNear(t, frame, -1) + c.Deficit + DeficitNear(t, frame, 1) + DeficitNear(t, frame, 2)) / 5;
        y = Math.Min(y, c.CeilingY);
        y += JumpOffset(t, c.Drop);
        // On a seat the hips are as high as the seat has them (DESIGN.md 121).
        if (c.Sit > 0)
            y += (c.Seat + Rig.SeatHip - y) * c.Sit;

        // The torso's word says the line from the pelvis to the chest. A rounded back bows
        // behind that line: the lower half stands up from it, the upper half (and with it the
        // shoulders and the head) leans further forward. The two halves keep their length, so
        // the chest comes a little nearer the pelvis.
        var trunk = new Trunk { C = c, Pelvis = new Vec3(c.P.X, y, c.P.Z) };
        var line = c.TorsoUp;
        // The spine stands on the hips: across is the hips' own left (wherever they are turned
        // to over the feet), square to the line, and the back rounds forward of that.
        var across = (c.HipLeft - line * c.HipLeft.Dot(line)).Normalized();
        var ahead = across.Cross(line);
        double bow = c.Round * Rig.RoundAngle * Math.PI / 180, cos = Math.Cos(bow), sin = Math.Sin(bow);
        trunk.Waist = trunk.Pelvis + (line * cos - ahead * sin) * (Rig.Spine / 2);
        trunk.Chest = trunk.Pelvis + line * (Rig.Spine * cos);
        trunk.Up = line * cos + ahead * sin;
        var before = across.Cross(trunk.Up);
        // The shoulders' row says where their line lies on the floor, from the feet. The chest turns
        // about its own up, on from where the hips have it, to put it there: upright that is the
        // difference of the two rows, under a lean more (a turn about a slanting spine shows less
        // from above). The shoulders, and what is said against the chest (`@body`, a hand on the
        // chest), go round with it. The head does not: its frame is the hips' turned back.
        var aim = c.Left * Math.Cos(c.Shoulders) - c.Fwd * Math.Sin(c.Shoulders);
        var square = Vec3.Up.Cross(aim);
        // A level spine that points square to the aim (bent over, turned toward it with the
        // torso's own direction): every turn about it shows the same line from above, so the
        // row is already met and the chest stays where the hips have it (atan2 of two rounding
        // errors would pick any turn, and warn of a shortfall that is not there).
        double a = across.Dot(square), b = before.Dot(square);
        double turn = Math.Abs(a) < 1e-9 && Math.Abs(b) < 1e-9 ? 0 : Math.Atan2(a, b);
        if ((across * Math.Cos(turn) - before * Math.Sin(turn)).Dot(aim) < 0)
            turn += Math.PI;
        turn = Math.Atan2(Math.Sin(turn), Math.Cos(turn));
        double most = Vocabulary.MaxChestTurn * Math.PI / 180;
        if (Math.Abs(turn) > most + 1e-9)
        {
            turn = Math.Sign(turn) * most;
            var reached = across * Math.Cos(turn) - before * Math.Sin(turn);
            trunk.Short = (Math.Atan2(-reached.Dot(c.Fwd), reached.Dot(c.Left)) * 180 / Math.PI, c.Shoulders * 180 / Math.PI,
                Math.Acos(Math.Clamp(line.Y, -1, 1)) * 180 / Math.PI);
        }
        double hipsCos = Math.Cos(c.Hips), hipsSin = Math.Sin(c.Hips), turnCos = Math.Cos(turn), turnSin = Math.Sin(turn);
        trunk.FaceLeft = across * hipsCos + before * hipsSin;
        trunk.FaceFwd = before * hipsCos - across * hipsSin;
        trunk.Left = across * turnCos - before * turnSin;
        trunk.Fwd = before * turnCos + across * turnSin;
        trunk.Head = trunk.Chest + trunk.Up * Rig.HeadUp;
        trunk.PelvisUp = Vec3.Up;
        return LeavesTheFeet ? OffTheFeet(trunk, t) : trunk;
    }

    // ---- The trunk off the feet (DESIGN.md 128). What carries the weight is on the floor at its place, and the trunk
    // is put from it: on a seat of floor and on the knees it stands on level hips as on the feet (the torso's row leans
    // it); on the hands, the head, the back and the front the whole body is tipped as the torso's row says, hips and all.

    /// <summary>How high above the floor a part that lies or stands on it is: the hips, the chest, the head, a knee.</summary>
    private const double HipsOnFloor = 0.10, ChestOnFloor = 0.11, HeadOnFloor = 0.11, KneeOnFloor = 0.05;
    /// <summary>How far past square to the shin a flexed foot lies, radians: 10 degrees, the ankle at 100 (as far as it goes, DESIGN.md 104).</summary>
    private const double FlexedPast = 10 * Math.PI / 180;
    /// <summary>How high an ankle and a wrist that rest on the floor are.</summary>
    private const double AnkleOnFloor = 0.05, HandOnFloor = 0.02;
    /// <summary>The least the hips are above the knees, kneeling sat back on the heels.</summary>
    private const double KneelLowest = 0.14;

    private static bool IsTipped(string kind) => kind is "hands" or "leftHand" or "rightHand" or "head" or "back" or "front";
    private static bool OnHands(string kind) => kind is "hands" or "leftHand" or "rightHand";
    private static bool OnKnees(string kind) => kind is "knees" or "leftKnee" or "rightKnee";

    /// <summary>How the whole body is tipped as the torso's row says, in the dancer's frame: a row read as rotations.</summary>
    private readonly struct TipOf : IChain<Quat>
    {
        public Quat Target(Seg? seg)
        {
            if (seg?.Dir is not { } d)
                return Quat.Identity;
            var up = new Vec3(d[0], d[1], d[2]).Normalized();
            if (seg.Facing is { } f)
            {
                // The chest faces where it is sent, as nearly as the spine's way lets it.
                var facing = new Vec3(f[0], f[1], f[2]);
                facing -= up * facing.Dot(up);
                if (facing.Length > 1e-6)
                {
                    facing = facing.Normalized();
                    return Quat.FromBasis(up.Cross(facing), up, facing);
                }
            }
            // The shortest tip from upright; straight down, tipped over forward (the chest looks back).
            var axis = Vec3.Up.Cross(up);
            double w = 1 + up.Y;
            double length = Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y + axis.Z * axis.Z + w * w);
            return length < 1e-6 ? new Quat(1, 0, 0, 0) : new Quat(axis.X / length, axis.Y / length, axis.Z / length, w / length);
        }

        public Quat Blend(Quat a, Quat b, double e) => Quat.Slerp(a, b, e);
        public bool Measures => false;
        public double Distance(Quat a, Quat b) => 0;
        public bool Curves => false;
        public Vec3 Place(Quat at) => default;
        public Quat Moved(Quat at, Vec3 by) => at;
    }

    /// <summary>How far above its hands the shoulders are, standing on them: the arms straight, or bent as their rows say (`arms { down.bent(90) }`).</summary>
    private double ReachOnHands(double t, string kind)
    {
        double Bent(List<Seg> row) => Chain(row, t, seg => seg?.Bend ?? 0, (a, b, e) => a + (b - a) * e, Dist);
        double bent = kind == "leftHand" ? Bent(_leftArm) : kind == "rightHand" ? Bent(_rightArm) : (Bent(_leftArm) + Bent(_rightArm)) / 2;
        return Rig.Arm * 0.999 * Rig.BentShare(Rig.UpperArm, Rig.Forearm, bent);
    }

    private Trunk OffTheFeet(Trunk stood, double t)
    {
        var (from, to, share) = BaseAt(t);
        if (from.Kind == Stand.Feet && to.Kind == Stand.Feet)
            return stood;
        var onto = On(to, stood, t);
        if (share >= 1 || from == to)
        {
            (onto.From, onto.To, onto.Share) = (from, to, share);
            return onto;
        }
        var off = On(from, stood, t);
        // Between a tipped body and one on level hips (the feet, a seat, the knees), both read the same torso's row, and
        // a standing torso sent further than level is turned over (its chest looks back) where the tipped one keeps the
        // facing its word says: half a turn apart about the spine (a cartwheel coming down from `down` through `right`
        // to `up`: the body spun round its spine in a third of a second). Past level only a tipped body is meant, so
        // from 60 degrees over to level the standing one takes the tipped one's facing. Short of level the two agree.
        if (IsTipped(from.Kind) != IsTipped(to.Kind))
        {
            if (IsTipped(from.Kind))
                onto = Faced(onto, off);
            else
                off = Faced(off, onto);
        }
        var trunk = Between(off, onto, Smooth(share));
        (trunk.From, trunk.To, trunk.Share) = (from, to, share);
        return trunk;

        static Trunk Faced(Trunk level, Trunk tipped)
        {
            double over = Math.Acos(Math.Clamp(tipped.Up.Dot(Vec3.Up), -1, 1)) * 180 / Math.PI;
            double share = Smooth(Math.Clamp((over - 60) / 30, 0, 1));
            var left = tipped.Left - level.Up * tipped.Left.Dot(level.Up);
            if (share <= 0 || left.Length < 1e-6 || level.Left.Length < 1e-6)
                return level;
            level.Left = Vec3.Slerp(level.Left.Normalized(), left.Normalized(), share);
            level.Fwd = level.Left.Cross(level.Up);
            level.FaceLeft = Vec3.Slerp(level.FaceLeft.Normalized(), level.Left, share);
            level.FaceFwd = Vec3.Slerp(level.FaceFwd.Normalized(), level.Fwd, share);
            return level;
        }
    }

    /// <summary>The trunk with all the weight on one base.</summary>
    private Trunk On(BaseSpan on, Trunk stood, double t)
    {
        var c = stood.C;
        if (on.Kind == Stand.Feet)
            return stood;
        var trunk = stood;
        trunk.Off = 1;
        if (!IsTipped(on.Kind))
        {
            // Level hips, as standing: the same trunk, its hips where the seat or the knees put them.
            Vec3 pelvis;
            if (on.Kind == "seat")
                pelvis = on.Point + Vec3.Up * HipsOnFloor;
            else
            {
                // On the knees the thighs stand up from them; the height row sits the hips back toward the heels.
                double high = Math.Clamp(Rig.Thigh - Math.Max(0, c.Drop - 0.02), KneelLowest, Rig.Thigh);
                pelvis = on.Point + Vec3.Up * (KneeOnFloor + high) - c.HipFwd * Math.Sqrt(Math.Max(0, Rig.Thigh * Rig.Thigh - high * high));
            }
            var move = pelvis - stood.Pelvis;
            trunk.Pelvis += move;
            trunk.Waist += move;
            trunk.Chest += move;
            trunk.Head += move;
            return trunk;
        }

        // Tipped: the spine points where the torso's row says, and the hips go with it.
        var ops = new TipOf();
        var tip = Chain<Quat, TipOf>(_torso, t, ref ops);
        Vec3 Room(Vec3 v) => c.Left * v.X + Vec3.Up * v.Y + c.Fwd * v.Z;
        Vec3 left = Room(tip.Rotate(new Vec3(1, 0, 0))), up = Room(tip.Rotate(new Vec3(0, 1, 0))), fwd = Room(tip.Rotate(new Vec3(0, 0, 1)));
        Vec3 chest;
        if (OnHands(on.Kind))
        {
            trunk.Reach = ReachOnHands(t, on.Kind);
            // The shoulders over the hands (over the one hand, its own shoulder).
            var between = on.Point + Vec3.Up * (HandOnFloor + trunk.Reach);
            if (on.Kind != "hands")
                between -= left * (Rig.ShoulderHalf * (on.Kind == "leftHand" ? 1 : -1));
            chest = between + up * Rig.ShoulderDrop;
        }
        else if (on.Kind == "head")
            chest = on.Point + Vec3.Up * HeadOnFloor - up * Rig.HeadUp;
        else
            chest = on.Point + Vec3.Up * ChestOnFloor;
        trunk.Chest = chest;
        trunk.Pelvis = chest - up * Rig.Spine;
        trunk.Waist = chest - up * (Rig.Spine / 2);
        trunk.Head = chest + up * Rig.HeadUp;
        // Nothing of the trunk is under the floor: the body is as high as its lowest part lies on it.
        double under = Math.Max(Math.Max(HipsOnFloor - trunk.Pelvis.Y, ChestOnFloor - trunk.Chest.Y), Math.Max(HeadOnFloor - trunk.Head.Y, 0));
        if (under > 0)
        {
            var lift = Vec3.Up * under;
            trunk.Pelvis += lift;
            trunk.Waist += lift;
            trunk.Chest += lift;
            trunk.Head += lift;
        }
        (trunk.Up, trunk.Left, trunk.Fwd, trunk.FaceLeft, trunk.FaceFwd, trunk.PelvisUp) = (up, left, fwd, left, fwd, up);
        trunk.Short = null;
        trunk.Tipped = 1;
        c.HipLeft = left;
        c.HipFwd = fwd;
        c.TorsoUp = up;
        trunk.C = c;
        return trunk;
    }

    /// <summary>The trunk on its way from one base to another.</summary>
    private static Trunk Between(Trunk a, Trunk b, double e)
    {
        static Vec3 Way(Vec3 x, Vec3 y, double e) => x.Length < 1e-9 || y.Length < 1e-9 ? (e < 0.5 ? x : y) : Vec3.Slerp(x.Normalized(), y.Normalized(), e);
        var trunk = b;
        trunk.Pelvis = Vec3.Lerp(a.Pelvis, b.Pelvis, e);
        trunk.Chest = Vec3.Lerp(a.Chest, b.Chest, e);
        trunk.Waist = Vec3.Lerp(a.Waist, b.Waist, e);
        trunk.Head = Vec3.Lerp(a.Head, b.Head, e);
        // (The spine keeps its length: the chest, the waist and the head from the hips, along the ways between.)
        var spine = trunk.Chest - trunk.Pelvis;
        if (spine.Length > 1e-6)
        {
            spine = spine.Normalized();
            var neck = Way(a.Head - a.Chest, b.Head - b.Chest, e);
            var half = Way(a.Waist - a.Pelvis, b.Waist - b.Pelvis, e);
            trunk.Chest = trunk.Pelvis + spine * (a.Chest - a.Pelvis).Length + spine * (((b.Chest - b.Pelvis).Length - (a.Chest - a.Pelvis).Length) * e);
            trunk.Waist = trunk.Pelvis + half * (Rig.Spine / 2);
            trunk.Head = trunk.Chest + neck * Rig.HeadUp;
        }
        // The body turns as one from the one to the other: its frame goes the shorter way round between the two, and
        // what each end says of its own body (which way the hips lie, where the face looks) goes with it. (Each way
        // taken round on its own, a left that pointed the opposite way at the two ends — a cartwheel coming down, the
        // standing body bent right over — went round another way than the up did: the shoulders came off the chest,
        // 18 cm, and the neck and the arms turned 90 degrees in a frame.)
        static Quat Frame(Vec3 left, Vec3 up)
        {
            up = up.Length < 1e-9 ? Vec3.Up : up.Normalized();
            left -= up * left.Dot(up);
            if (left.Length < 1e-6)
            {
                var any = Math.Abs(up.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 0, 1);
                left = any - up * any.Dot(up);
            }
            left = left.Normalized();
            return Quat.FromBasis(left, up, left.Cross(up));
        }
        Quat frameA = Frame(a.Left, a.Up), frameB = Frame(b.Left, b.Up), frame = Quat.Slerp(frameA, frameB, e);
        Vec3 Carried(Vec3 x, Vec3 y)
        {
            if (x.Length < 1e-9 || y.Length < 1e-9)
                return e < 0.5 ? x : y;
            return frame.Rotate(Vec3.Slerp(frameA.Inverse.Rotate(x.Normalized()), frameB.Inverse.Rotate(y.Normalized()), e));
        }
        // The chest's own up is the way from the waist to it (what is written of the bones is read off the joints).
        var chestUp = trunk.Chest - trunk.Waist;
        trunk.Up = chestUp.Length > 1e-6 ? chestUp.Normalized() : frame.Rotate(Vec3.Up);
        var chestLeft = frame.Rotate(new Vec3(1, 0, 0));
        chestLeft -= trunk.Up * chestLeft.Dot(trunk.Up);
        trunk.Left = chestLeft.Length > 1e-6 ? chestLeft.Normalized() : Way(a.Left, b.Left, e);
        trunk.Fwd = trunk.Left.Cross(trunk.Up);
        trunk.FaceLeft = Carried(a.FaceLeft, b.FaceLeft);
        trunk.FaceFwd = Carried(a.FaceFwd, b.FaceFwd);
        trunk.PelvisUp = Carried(a.PelvisUp, b.PelvisUp);
        trunk.Off = a.Off + (b.Off - a.Off) * e;
        trunk.Tipped = a.Tipped + (b.Tipped - a.Tipped) * e;
        trunk.Reach = a.Reach + (b.Reach - a.Reach) * e;
        var c = b.C;
        c.HipLeft = Carried(a.C.HipLeft, b.C.HipLeft);
        c.HipFwd = Carried(a.C.HipFwd, b.C.HipFwd);
        c.TorsoUp = Carried(a.C.TorsoUp, b.C.TorsoUp);
        trunk.C = c;
        trunk.Short = null;
        return trunk;
    }

    /// <summary>A place on this body, for another dancer to reach or look at. Heights include a lift.</summary>
    /// <param name="side">The side of this body the place is on (a hand, a shoulder).</param>
    /// <param name="asking">The side of the asker's arm that reaches.</param>
    /// <param name="beside">The asker is this body's neighbour (`neighbor.hand`): unwritten, two hands meet beside the hips.</param>
    private Vec3 PlaceAt(string part, int side, double t, FigureSolver asker, double? level = null, int asking = 0, bool beside = false)
    {
        var trunk = TrunkAt(t);
        var lifted = Vec3.Up * trunk.C.Float;
        switch (part)
        {
            case "head": return trunk.Head + lifted;
            case "chest": return trunk.Chest + trunk.Fwd * 0.10 + lifted;
            case "shoulder": return trunk.Shoulder(side) + lifted;
        }
        if (asking == 0)
            asking = side;

        // A hand. If this arm is reaching for the asker's hand at the same moment, neither hand
        // is anywhere yet: the two meet half-way between the shoulders, at the height of a handshake.
        // (Its hand of that side, whichever way each names the other's: `hand`, `leftHand`, the neighbour's.)
        var current = Arriving(side, t);
        var held = HandFor(current, side, asker, asking) ? current : null;
        // Two that let go of each other at once: each arm leaves the place where they met, not the other's hand
        // on its way down (leaving that, the arm's way began anew at every moment, and from hands held high the
        // upper arm turned 131° in a frame).
        if (held is null && current is not null && !asker.HandFor(asker.Arriving(asking, t), asking, this, side)
            && ArmRow(side).Take(ArmRow(side).IndexOf(current)).LastOrDefault(s => s.Kind != SegKinds.Hold) is { } before && HandFor(before, side, asker, asking))
            held = before;
        if (held is not null || _posing > 0)
        {
            var mine = trunk.Shoulder(side) + lifted;
            var theirs = asker.TrunkAt(t) is var other ? other.Shoulder(asking) + Vec3.Up * other.C.Float : mine;
            // Lifted above the heads, the place leans as the two chests do: under a bow the joined hands go forward
            // with the backs, the arms in one line with them (upright over a bowed back they were bent back at the shoulder).
            var leans = asker.TrunkAt(t).C.TorsoUp + trunk.C.TorsoUp;
            var met = Meeting(mine, theirs, level ?? (beside || held is { Neighbor: true } ? -1 : null), leans.Length > 1e-6 ? leans.Normalized() : null);
            // A handshake (the hands of the same side, at the height of one: DESIGN.md 150): the two palms meet, side by side.
            // Both wrists went to the one place, and the hands were in each other (the user, Zundamon's and Metan's). Each
            // wrist stays back from it toward its own shoulder, as far as the middle of the palm is from the wrist, and to
            // its own hand's side by half a hand's thickness: right hands each to their own right, palm to palm.
            if (side == asking && held is not { Neighbor: true } && !beside && level is null)
            {
                var askerChest = asker.TrunkAt(t).Chest;
                var toAsker = new Vec3(askerChest.X - trunk.Chest.X, 0, askerChest.Z - trunk.Chest.Z);   // along the line between the two chests
                if (toAsker.Length > 1e-6)
                {
                    toAsker = toAsker.Normalized();
                    var askerSide = Vec3.Up.Cross(toAsker) * -asking;   // the asker's own left is up × its way forward (-toAsker)
                    met += toAsker * HandshakeWristBack + askerSide * HandshakeAside;
                }
            }
            return met;
        }
        return Pose(t, out _)[side == 1 ? Rig.LHand : Rig.RHand];
    }

    private List<Seg> ArmRow(int side) => side == 1 ? _leftArm : _rightArm;

    /// <summary>The word of an arm's row that is arriving at t (or there, and held), not one that starts there: at the instant two hands meet they are still reaching.</summary>
    private Seg? Arriving(int side, double t)
    {
        var arm = ArmRow(side);
        return arm.LastOrDefault(s => s.T0 < t - 1e-9 && s.Kind != SegKinds.Hold) ?? arm.FirstOrDefault(s => s.T0 <= t && s.Kind != SegKinds.Hold);
    }

    /// <summary>Whether a word of this arm's row sends its hand to <paramref name="other"/>'s hand of the side <paramref name="theirs"/>.</summary>
    private bool HandFor(Seg? seg, int side, FigureSolver other, int theirs) =>
        seg is { Kind: SegKinds.Reach } && Vocabulary.HandSide(seg.Part, side, seg.Neighbor) == theirs && Aim(seg, side).Other == other;

    /// <summary>Where two hands that reach for each other meet: half-way between the two shoulders; with a level (b.hand.high) above the heads, at the shoulders or by the hips, and unwritten at the height of a handshake.</summary>
    private static Vec3 Meeting(Vec3 mine, Vec3 theirs, double? level, Vec3? lean = null)
    {
        var middle = (mine + theirs) * 0.5;
        double y = level switch
        {
            > 0 => Math.Max(mine.Y, theirs.Y) + 0.40,
            0 => middle.Y,
            < 0 => Math.Min(mine.Y, theirs.Y) - 0.45,
            _ => Math.Min(mine.Y, theirs.Y) - 0.25,
        };
        // (Above the heads: up along the chests, which is straight up when they stand.)
        if (level > 0 && lean is { } up)
        {
            var from = new Vec3(middle.X, Math.Max(mine.Y, theirs.Y), middle.Z);
            return from + up * 0.40;
        }
        return new Vec3(middle.X, y, middle.Z);
    }

    /// <summary>How far out from straight up the free arm of the end of a line is lifted with the joined hands (`neighbor.hand.high`, nobody on that side), radians.</summary>
    private const double FreeHandOut = 35 * Math.PI / 180;
    /// <summary>A handshake's wrists (DESIGN.md 150): each this far back from where the palms meet (metres: the middle of a palm
    /// from its wrist), and this far to its own hand's side (half a hand's thickness).</summary>
    private const double HandshakeWristBack = 0.07, HandshakeAside = 0.025;
    /// <summary>A neighbour is within this of the dancer, metres, and no further before or behind than this many times as far to the side (60° off the side).</summary>
    private const double NeighborWithin = 2.5, NeighborOff = 1.75, NeighborAside = 0.25;

    /// <summary>The other dancer a reach is sent to, and the side of its body the place is on (null: `neighbor`, and nobody stands on that side).</summary>
    public (FigureSolver? Other, int Side) Aim(Seg seg, int side)
    {
        int theirs = Vocabulary.HandSide(seg.Part, side, seg.Neighbor);
        if (theirs == 0)
            theirs = seg.Neighbor ? -side : side;
        if (!seg.Neighbor)
            return (seg.Target is null ? null : _others(seg.Target), theirs);
        if (!_neighbors.TryGetValue(seg, out var found))
            _neighbors[seg] = found = NeighborAt(seg.T1, side);
        return (found, theirs);
    }

    /// <summary>Whoever stands nearest on a side of the dancer (1 left, -1 right) at beat t, of any role; null for nobody.</summary>
    private FigureSolver? NeighborAt(double t, int side)
    {
        t = Clamp(t);
        var here = WeightAt(t);
        double yaw = YawAt(t);
        Vec3 left = Vec3.Left(yaw), fwd = Vec3.Forward(yaw);
        FigureSolver? nearest = null;
        double least = NeighborWithin;
        foreach (var other in _everybody())
        {
            if (other == this)
                continue;
            var off = other.WeightAt(t) - here;
            double aside = off.Dot(left) * side, ahead = Math.Abs(off.Dot(fwd)), far = off.Length;
            // (Two the same way off: the one whose name comes first, whatever order they are asked in.)
            if (aside < NeighborAside || ahead > aside * NeighborOff || far > least
                || (far == least && nearest is not null && string.CompareOrdinal(other._dancer.Id, nearest._dancer.Id) > 0))
                continue;
            (nearest, least) = (other, far);
        }
        return nearest;
    }

    /// <summary>
    /// The hands a word sends to another dancer's hand (DESIGN.md 134): for each, whose hand and which, and how much the
    /// hand is there at each frame (1 at the word and while it holds, the eased share on the way). The preview brings
    /// two characters' hands together by it, whose arms are not the figure's. Null when no row does.
    /// </summary>
    public List<ClipJoin>? Joins(double[] beatOfFrame)
    {
        List<ClipJoin>? joins = null;
        foreach (var (hand, side, segs) in new[] { ("right", -1, _rightArm), ("left", 1, _leftArm) })
        {
            var aims = segs.Where(s => s.Kind == SegKinds.Reach && Vocabulary.HandSide(s.Part, side, s.Neighbor) != 0)
                .Select(s => (Seg: s, Aim: Aim(s, side))).Where(a => a.Aim.Other is not null).ToList();
            foreach (var (other, theirs) in aims.Select(a => a.Aim).Distinct())
            {
                var with = aims.Where(a => a.Aim == (other, theirs)).Select(a => a.Seg).ToHashSet();
                bool micHand = _dancer.Mic is { } mic && (mic == "both" || (mic == "left") == (side == 1));
                var weight = new List<float>(beatOfFrame.Length);
                bool any = false;
                foreach (double t in beatOfFrame)
                {
                    double w = Chain<double>(segs, t, seg => seg is not null && with.Contains(seg) ? 1 : 0, (a, b, e) => a + (b - a) * e);
                    if (w > 0 && micHand && _micPhrases.Count > 0)
                        w *= 1 - MicUp(t);
                    if (w > 0 && Juggling is { } juggling)
                        w *= 1 - juggling.Weight(Seconds(t));
                    weight.Add((float)Math.Round(Math.Clamp(w, 0, 1), 3));
                    any |= weight[^1] > 0;
                }
                if (any)
                    (joins ??= []).Add(new ClipJoin(hand, other!._dancer.Id, theirs == 1 ? "left" : "right", weight));
            }
        }
        return joins;
    }

    /// <summary>How far beyond the arm's length the place a reach is sent to lies when it arrives (negative: within reach).</summary>
    public double ReachShortfall(Seg seg, int side)
    {
        if (Aim(seg, side) is not ({ } other, var theirs))
            return 0;
        _posing++;
        try
        {
            var trunk = TrunkAt(seg.T1);
            var shoulder = trunk.Shoulder(side) + Vec3.Up * trunk.C.Float;
            return (other.PlaceAt(seg.Part!, theirs, seg.T1, this, seg.Level, side, seg.Neighbor) - shoulder).Length - Rig.Arm;
        }
        finally
        {
            _posing--;
        }
    }

    public Vec3[] Pose(double t, out PoseProblems problems) => Pose(t, out problems, out _);

    /// <param name="written">The pose as the words have it, before the body follows through (DESIGN.md 153): what is too fast is judged on it.</param>
    public Vec3[] Pose(double t, out PoseProblems problems, out Vec3[] written)
    {
        _posing++;
        try
        {
            written = RawPose(t, out problems);
            SoftenTakeoutArms(t, written);
            return Followed(t, written);
        }
        finally
        {
            _posing--;
        }
    }

    /// <summary>
    /// Takeouts: each arm's elbow and hand, off its shoulder, the Gaussian mean of the poses a little before and after
    /// (<see cref="TakeoutArmSoften"/>), the bones then their own lengths again. The arm is built of parts (the swipe's arc,
    /// the arm's own shape out past the face, the elbow opening, the way down) each eased in over the last, and where one
    /// comes in the hand and the elbow turned or sped up at once (the user, 2026-11-25: the whole arm smooth).
    /// </summary>
    private void SoftenTakeoutArms(double t, Vec3[] pose)
    {
        if (Juggling is not { } juggling)
            return;
        double sec = Seconds(t), weight = juggling.TakeoutAt(sec) * juggling.Weight(sec);
        if (weight <= 0)
            return;
        // Nine samples, two thirds of a spread apart (half a spread, two spreads either way, until the depth was softened
        // over longer: the same nine now reach 0.13 s either way, 1.7 of the depth's spreads).
        const int Reach = 4;
        double step = TakeoutSoftenStep * PerSecond(t);
        var sums = new Vec3[4];
        // How far forward they are, softened over longer (TakeoutDepthSoften) from the same poses.
        var depths = new double[4];
        var across = pose[Rig.LShoulder] - pose[Rig.RShoulder];
        var forward = new Vec3(across.X, 0, across.Z).Cross(Vec3.Up);
        forward = forward.Length > 1e-6 ? forward.Normalized() : new Vec3(0, 0, 0);
        double total = 0, depthTotal = 0, steps = TakeoutArmSoften / TakeoutSoftenStep, depthSteps = TakeoutDepthSoften / TakeoutSoftenStep;
        for (int k = -Reach; k <= Reach; k++)
        {
            var near = k == 0 ? pose : PoseCore(Math.Max(0, t + k * step), out _);
            double w = Math.Exp(-0.5 * (k / steps) * (k / steps)), deep = Math.Exp(-0.5 * (k / depthSteps) * (k / depthSteps));
            total += w;
            depthTotal += deep;
            for (int s = 0; s < 2; s++)
            {
                int first = s == 0 ? Rig.LShoulder : Rig.RShoulder;
                sums[s * 2] += (near[first + 1] - near[first]) * w;
                sums[s * 2 + 1] += (near[first + 2] - near[first]) * w;
                depths[s * 2] += (near[first + 1] - near[first]).Dot(forward) * deep;
                depths[s * 2 + 1] += (near[first + 2] - near[first]).Dot(forward) * deep;
            }
        }
        for (int s = 0; s < 2; s++)
        {
            int first = s == 0 ? Rig.LShoulder : Rig.RShoulder;
            var shoulder = pose[first];
            Vec3 elbowOff = sums[s * 2] * (1 / total), handOff = sums[s * 2 + 1] * (1 / total);
            elbowOff += forward * (depths[s * 2] / depthTotal - elbowOff.Dot(forward));
            handOff += forward * (depths[s * 2 + 1] / depthTotal - handOff.Dot(forward));
            // (Less while the hand swings its 3 down and up into the throw: Juggling.TakeoutCrisp.)
            double soft = weight * (1 - Juggling.TakeoutCrispShare * juggling.TakeoutCrisp(s == 0 ? 1 : 0, sec));
            var hand = Vec3.Lerp(pose[first + 2], shoulder + handOff, soft);
            var bendWay = Vec3.Lerp(pose[first + 1] - shoulder, elbowOff, soft);
            var (elbow, reached) = TwoBone(shoulder, hand, Rig.UpperArm, Rig.Forearm, bendWay);
            pose[first + 1] = elbow;
            pose[first + 2] = reached;
        }
    }

    // ---- The rows a pose reads, each as a struct (IChain): what a word of the row means is made of the pose so far
    // (the trunk, the head, the other leg), and written as lambdas over PoseCore's locals every pose made a dozen
    // objects for them (DESIGN.md 120.12). The words are the same.

    /// <summary>Where the face looks, in the room: a written direction from the way the feet face (with `.body`, the chest), or at another dancer; unwritten, along the chest.</summary>
    private readonly struct GazeOf(FigureSolver solver, double t, Vec3 head, Vec3 lifted, Vec3 faceLeft, Vec3 torsoUp, Vec3 faceFwd, Vec3 left, Vec3 fwd, double tipped = 0) : IChain<Vec3>
    {
        public Vec3 Target(Seg? seg)
        {
            if (seg?.Kind == SegKinds.Reach && solver._others(seg.Target!) is { } other)
                return (other.PlaceAt(seg.Part!, seg.Part == "rightHand" ? -1 : 1, t, solver) - (head + lifted)).Normalized();
            if (seg?.Dir is { } d)
            {
                // A tipped body (on the hands, the head, the back: DESIGN.md 128) has no level of its own to look along:
                // its head's word is measured from the chest, as with `.body`. (From the feet's level, a head sent `fwd`
                // looked down its own neck lying on the back, and what is written of the bones turned it half round in a frame.)
                Vec3 body = faceLeft * d[0] + torsoUp * d[1] + faceFwd * d[2], room = left * d[0] + Vec3.Up * d[1] + fwd * d[2];
                if (seg.Body || tipped >= 1)
                    return body;
                if (tipped <= 0)
                    return room;
                // On the way over, from a frame that turns from the one to the other as the body does: the two ways
                // themselves can be opposite (upside down), and a way between them taken round by itself passes along
                // the neck, where the head has no way to be upright.
                var bodyLeft = faceLeft - torsoUp * faceLeft.Dot(torsoUp);
                if (bodyLeft.Length < 1e-6 || torsoUp.Length < 1e-6)
                    return body;
                bodyLeft = bodyLeft.Normalized();
                var up = torsoUp.Normalized();
                var between = Quat.Slerp(Quat.FromBasis(left, Vec3.Up, fwd), Quat.FromBasis(bodyLeft, up, bodyLeft.Cross(up)), tipped);
                return between.Rotate(new Vec3(d[0], d[1], d[2]));
            }
            return faceFwd;
        }

        public Vec3 Blend(Vec3 a, Vec3 b, double e) => FigureSolver.Blend(a, b, e, faceFwd);
        public bool Measures => true;
        public double Distance(Vec3 a, Vec3 b) => Dist(a, b);
        public bool Curves => true;
        public Vec3 Place(Vec3 at) => at;
        public Vec3 Moved(Vec3 at, Vec3 by) => Aside(at, by);
    }

    /// <summary>How far the line of the eyes is tilted (`tilt`), radians; unwritten, as the neck has it.</summary>
    private readonly struct TiltOf(double square) : IChain<double>
    {
        public double Target(Seg? seg) => seg?.Tilt is { } d ? d * Math.PI / 180 : square;
        public double Blend(double a, double b, double e) => a + (b - a) * e;
        public bool Measures => true;
        public double Distance(double a, double b) => Dist(a, b);
        public bool Curves => false;
        public Vec3 Place(double at) => default;
        public double Moved(double at, Vec3 by) => at;
    }

    /// <summary>
    /// An arm's row at a pose: where each word puts the hand from the shoulder and which way it sends the elbow, and
    /// how the arm goes from one word to the next. Made of the pose so far (the trunk, the head, the gaze).
    /// </summary>
    private struct ArmOf(FigureSolver solver, double t, int side, Vec3 shoulder, Vec3 lifted, bool holdsMic, double swing, Vec3 pole, List<Seg> armSegs,
        CoreState c, Vec3 pelvis, Vec3 chest, Vec3 head, Vec3 gaze, Vec3 neck, Vec3 torsoUp, Vec3 torsoLeft, Vec3 torsoFwd, Vec3 faceLeft, Vec3 faceFwd, Vec3 lap, Vec3 onThigh, Vec3 onKnee, double tipped = 0)
        : IChain<(Vec3 Offset, Vec3 Bend)>
    {
        // An arm that hangs: the upper arm straight down, the elbow a little bent, so the hand
        // is in front of the shoulder. The elbow bends back from the line to the hand; with
        // the hand under the shoulder it is the elbow that goes behind the body, and on a
        // character the whole arm reads as held back (and is hidden in the hip and the clothes).
        // Swung about the shoulder's left-right line by `swing` radians (forward is positive), the elbow
        // bending a little more as the arm comes in front.
        private Vec3 Hang(Vec3 left, Vec3 up, Vec3 fwd, double swing = 0)
        {
            double bent = (Rig.RestElbow + SwingElbow * Math.Max(0, swing) / SwingMost) * Math.PI / 180;
            double below = Rig.UpperArm + Rig.Forearm * Math.Cos(bent), front = Rig.Forearm * Math.Sin(bent);
            double cos = Math.Cos(swing), sin = Math.Sin(swing);
            return left * (0.06 * side) - up * (below * cos - front * sin) + fwd * (front * cos + below * sin);
        }

        // Sitting, an arm that would hang rests its hand on the thigh instead (hanging, it went into the seat).
        private Vec3 Rest(Vec3 hang) => c.Sit > 0 ? Vec3.Lerp(hang, lap - shoulder, c.Sit) : hang;

        private Vec3 Offset(Seg? seg)
        {
            // An arm nobody wrote hangs, and swings while the feet walk. One that holds a mic holds it before
            // the belly, the elbow bent: a singer between phrases does not let it dangle.
            if (seg is null)
            {
                if (holdsMic)
                    return chest + torsoFwd * 0.22 - torsoUp * 0.35 + torsoLeft * (0.10 * side) - shoulder;
                var hangs = Rest(Hang(c.Left, Vec3.Up, c.Fwd, swing));
                // A body tipped off its feet (lying, upside down: DESIGN.md 128): an arm nobody wrote lies along it.
                return tipped > 0 ? Vec3.Lerp(hangs, Hang(torsoLeft, torsoUp, torsoFwd), tipped) : hangs;
            }
            if (seg.Kind == SegKinds.Reach)
            {
                if (solver.Aim(seg, side) is ({ } other, var theirs))
                    return other.PlaceAt(seg.Part!, theirs, t, solver, seg.Level, side, seg.Neighbor) - (shoulder + lifted);
                // `neighbor.hand` with nobody on that side (the ends of a line): there is no hand to take, and the arm
                // is as an arm nobody wrote (it hangs, and swings in a walk). Reaching where a neighbour's hand would be,
                // it took the hand of somebody invisible (the user, DESIGN.md 141). Lifted above the heads with the
                // line (`neighbor.hand.high`) the free arm goes up too, open and out: a line's ends do (and not to
                // somebody who is not there).
                if (seg.Neighbor && seg.Part == "hand" && seg.Level > 0)
                    return (c.Left * (side * Math.Sin(FreeHandOut)) + torsoUp * Math.Cos(FreeHandOut)) * (Rig.Arm * 0.97);   // with the chest: in a bow the lifted arm leans as the back does
                return Offset(null);
            }
            if (seg.Kind == SegKinds.Anchor)
            {
                var place = seg.Anchor switch
                {
                    "hip" => pelvis + c.HipLeft * (0.17 * side) + Vec3.Up * 0.06 + c.HipFwd * 0.02,
                    "chest" => chest + torsoFwd * 0.13 - torsoUp * 0.14 + torsoLeft * (0.04 * side),
                    // The head and the belly are not turned with the chest on the hips: the head is over it, the belly under it.
                    "head" => head + faceLeft * (0.13 * side) + torsoUp * 0.02,
                    "chin" => head + faceFwd * 0.14 - torsoUp * 0.12 + faceLeft * (0.06 * side),
                    // On the head as it is (looking up, tilted): in front of the brow, a little to its own side.
                    "forehead" => head + gaze * 0.13 + neck.Normalized() * 0.07 + faceLeft * (0.04 * side),
                    // The belly is on the hips: it goes round with them, and no further.
                    "belly" => pelvis + torsoUp * 0.18
                        + (faceFwd * Math.Cos(c.Hips) + faceLeft * Math.Sin(c.Hips)) * 0.13
                        + (faceLeft * Math.Cos(c.Hips) - faceFwd * Math.Sin(c.Hips)) * (0.03 * side),
                    // The wrist low in front of the chest toward the other side, the hand up on that shoulder; the right
                    // forearm on top, in front of the left, so that arms folded so cross and do not go through each other
                    // (DESIGN.md 154. At the shoulder's height, on a character the hands stood up before the face).
                    "shoulder.across" => chest - torsoLeft * (Rig.ShoulderHalf * 0.5 * side) - torsoUp * AcrossShoulderBelow
                        + torsoFwd * (AcrossShoulderAhead + (side < 0 ? AcrossShoulderOnTop : 0)),
                    "clap" => chest + torsoFwd * 0.28 - torsoUp * 0.12 + torsoLeft * (0.025 * side),   // the wrists 5 cm apart: a hand is that thick (DESIGN.md 95)
                    // On the leg of its own side, wherever the leg is (DESIGN.md 127).
                    "thigh" => onThigh,
                    "knee" => onKnee,
                    _ => shoulder + torsoUp * 0.06 + torsoFwd * 0.05,
                };
                return place - shoulder;
            }
            var d = seg.Dir!;
            if (seg.Floor)
            {
                // The hand on the floor that way (`side.floor`, DESIGN.md 128): as far out as the arm, straight or bent
                // as it says, reaches down to it from the shoulder; `down.floor`, or a shoulder higher than the arm
                // is long, under the shoulder (as near the floor as it gets).
                var way = c.Left * d[0] + c.Fwd * d[2];
                double drop = shoulder.Y + lifted.Y - HandOnFloor;
                double arm = Rig.Arm * 0.999 * Rig.BentShare(Rig.UpperArm, Rig.Forearm, seg.Bend ?? 0);
                if (way.Length < 1e-6 || drop >= arm)
                    return -Vec3.Up * Math.Min(Math.Max(drop, 0.05), Rig.Arm * 0.999);
                return way.Normalized() * Math.Sqrt(Math.Max(0, arm * arm - drop * drop)) - Vec3.Up * drop;
            }
            // `down` is the arm hanging, the same shape as an arm nobody wrote: on a body with
            // flesh the hand is not under the shoulder joint. (`down.bent` is still the short arm straight down, and `down.bent(0)` the straight arm.)
            if (d[1] < -0.9999 && seg.Bend is null && seg.Pole is null)
                return seg.Body ? Hang(torsoLeft, torsoUp, torsoFwd) : Rest(Hang(c.Left, Vec3.Up, c.Fwd));
            return ClearOfHead(solver.Varied(seg, Frame(seg, d)) * Reach(seg, Rig.UpperArm, Rig.Forearm, seg.Bend == 0 ? 0.999 : solver.StraightArm));
        }

        // An arm sent in a direction does not go through the head (DESIGN.md 146): straight up and in across the
        // middle (`up.across(25)`, the waves overhead of `waveOverhead`), the arm went up in the plane of the shoulders,
        // the upper arm 6 cm from the middle of the head, and on a character it swung behind the neck (the user). An
        // arm whose line from the shoulder comes nearer the head's middle than HeadClear is turned forward about the
        // shoulder, as little as clears it, as a person raises the arms a little in front to wave across overhead.
        // The least turn that clears is found by halving, so it grows evenly as the arm comes in: an arm clear of the
        // head is not moved at all. Places on the head (`head`, `forehead`, `chin`) are anchors, and not this.
        private Vec3 ClearOfHead(Vec3 offset)
        {
            double length = offset.Length;
            if (length < 1e-6)
                return offset;
            var toHead = head - shoulder;
            double Apart(Vec3 v)
            {
                double along = Math.Clamp(toHead.Dot(v) / v.Dot(v), 0, 1);
                return (toHead - v * along).Length;
            }
            if (Apart(offset) >= HeadClear)
                return offset;
            var arm = offset * (1 / length);
            var ahead = torsoFwd - arm * torsoFwd.Dot(arm);
            if (ahead.Length < 1e-6)
                return offset;
            ahead = ahead.Normalized();
            Vec3 Turned(double a) => (arm * Math.Cos(a) + ahead * Math.Sin(a)) * length;
            double most = HeadClearMost * Math.PI / 180;
            if (Apart(Turned(most)) < HeadClear)
                return Turned(most);
            double lo = 0, hi = most;
            for (int k = 0; k < 24; k++)
            {
                double mid = (lo + hi) / 2;
                if (Apart(Turned(mid)) < HeadClear)
                    lo = mid;
                else
                    hi = mid;
            }
            return Turned(hi);
        }

        // The room's frame by default (a notator's "standard cross": down is the floor
        // even when the torso leans); the torso's own frame when the event says @body.
        private Vec3 Frame(Seg seg, double[] d) => seg.Body
            ? torsoLeft * d[0] + torsoUp * d[1] + torsoFwd * d[2]
            : c.Left * d[0] + Vec3.Up * d[1] + c.Fwd * d[2];

        // Where the elbow points is decided at the poses the text names, and carried between
        // them with the arm (see where the pole is made, in PoseCore).
        public (Vec3 Offset, Vec3 Bend) Target(Seg? seg)
        {
            if (seg?.Kind == SegKinds.Stay)
            {
                // The arm as the words before the `stay` have it (when its place is being found), or
                // reaching for that place in the room; the elbow pointing as the word before sent it.
                var before = armSegs.Take(armSegs.IndexOf(seg)).ToList();
                if (solver._staying.Contains(seg))
                {
                    var again = this;
                    return Chain<(Vec3 Offset, Vec3 Bend), ArmOf>(before, seg.T0, ref again);
                }
                var kept = StayHand(seg) - (shoulder + lifted);
                var sent = before.LastOrDefault(s => s.Kind is not (SegKinds.Hold or SegKinds.Stay));
                return (kept, Across(sent?.Pole is { } p ? Frame(sent, p) : Raised(kept), kept.Normalized()));
            }
            var offset = Offset(seg);
            // A hand at the forehead holds its elbow out to the side (a salute), unless told otherwise.
            var sentTo = seg?.Pole is { } towards ? Frame(seg, towards)
                : seg is { Kind: SegKinds.Anchor, Anchor: "forehead" } ? torsoLeft * side
                // Arms folded on the chest hang their elbows down in front: sent out and back as a hanging arm's, they
                // stood out at the shoulders' height and the hands stood up before the face.
                : seg is { Kind: SegKinds.Anchor, Anchor: "shoulder.across" } ? torsoFwd * 0.3 - torsoUp
                : Raised(offset, seg?.Kind == SegKinds.Reach ? ReachingElbowBack : RaisedElbowBack);
            return (offset, Across(sentTo, offset.Normalized()));
        }

        // Where an elbow points by itself on an arm raised above the shoulder (DESIGN.md 147): out and back, in the room.
        // The pole of a hanging arm (down, back and a little out), carried square to an arm overhead, left the palm facing
        // out, and on an arm overhead and in across the middle (turned forward past the head, 146) facing back and out, a
        // turn of the upper arm no shoulder makes (the user). A person turns the upper arm out as the arm rises, so that
        // overhead the palm faces forward and out. From level up to RaisedFully degrees above it the pole goes over evenly.
        // It is the pole of the words (each word's elbow) and of the way between two (AroundTheElbow measures from it):
        // the hanging arm's, mostly down, lies along an arm overhead, and the way measured from it turned over there.
        private Vec3 Raised(Vec3 offset, double backDegrees = RaisedElbowBack)
        {
            if (offset.Length < 1e-6)
                return pole;
            double above = offset.Normalized().Y;
            // (Raised in the room, on a body standing up: a body tipped off its feet, on the floor, has its arms' poles as they were.)
            double share = Smooth(Math.Clamp(above / Math.Sin(RaisedFully * Math.PI / 180), 0, 1)) * (1 - tipped);
            if (share <= 0)
                return pole;
            double back = backDegrees * Math.PI / 180;
            var raised = c.Left * (side * Math.Cos(back)) - c.Fwd * Math.Sin(back);
            // Not for an arm that reaches across the body, forward and up (hello.shosa's `desuwa`): out and back is nearly
            // along it there, the part of it square to the arm was a few centimetres, and the elbow leapt 26 cm in a
            // frame. From that far round toward it the hanging arm's pole takes over again; an arm overhead and in
            // across the middle (waveOverhead's) is well short of it.
            share *= Smooth(Math.Clamp((0.9 + raised.Dot(offset.Normalized())) / 0.25, 0, 1));
            if (share <= 0)
                return pole;
            return Vec3.Slerp(pole.Normalized(), raised, share);
        }

        public (Vec3 Offset, Vec3 Bend) Blend((Vec3 Offset, Vec3 Bend) a, (Vec3 Offset, Vec3 Bend) b, double e)
        {
            var offset = FigureSolver.Blend(a.Offset, b.Offset, e, c.Fwd);
            // On the way to the forehead the hand comes in across late, rising on its own side, and the elbow goes
            // out at once, so the hand does not cross the chest (DESIGN.md 87.4).
            // Away from it the other way round: the hand goes out to its side at once and the elbow comes in last
            // (trial 27: down from the salute the hand crossed 17 cm past the middle of the chest).
            bool toBrow = solver._toForehead, fromBrow = solver._fromForehead;
            if (toBrow || fromBrow)
            {
                double la = a.Offset.Dot(torsoLeft), lb = b.Offset.Dot(torsoLeft), now = offset.Dot(torsoLeft);
                double sideways = toBrow ? e * e : 1 - (1 - e) * (1 - e);
                offset += torsoLeft * ((la + (lb - la) * sideways) - now);
            }
            var axis = offset.Normalized();
            Vec3? from = Carry(a.Bend, a.Offset.Normalized(), axis), to = Carry(b.Bend, b.Offset.Normalized(), axis);
            double eb = toBrow ? Math.Min(1, 3 * e) : fromBrow ? Math.Max(0, 3 * e - 2) : e;
            var between = from is null || to is null ? from ?? to ?? Raised(axis) : AroundTheElbow(from.Value, to.Value, eb, axis);
            return (offset, Across(between, axis));
        }

        public bool Measures => true;
        public double Distance((Vec3 Offset, Vec3 Bend) a, (Vec3 Offset, Vec3 Bend) b) => Dist(a.Offset, b.Offset);
        public bool Curves => true;
        public Vec3 Place((Vec3 Offset, Vec3 Bend) at) => at.Offset;

        // The hand a little aside, no further from the shoulder than the arm is long; the elbow square to the arm as it now lies.
        public (Vec3 Offset, Vec3 Bend) Moved((Vec3 Offset, Vec3 Bend) at, Vec3 by)
        {
            var offset = at.Offset + by;
            double most = (Rig.UpperArm + Rig.Forearm) * 0.999;
            if (offset.Length < 1e-6)
                return at;
            if (offset.Length > most)
                offset = offset * (most / offset.Length);
            var bend = Across(at.Bend, offset.Normalized());
            return (offset, bend.Length < 1e-6 ? at.Bend : bend);
        }

        // From where the elbow points at one word to where it points at the next, both carried to the arm as it
        // is now (square to it). The shorter way round can lead the elbow through pointing up and in, the way an
        // elbow does not go, and where the two are opposite it picked one side and then the other: down from
        // overhead to a clap, the elbow went from above the shoulder to below it in a frame (DESIGN.md 95). The
        // angles are measured from where an elbow points by itself (the pole, square to the arm), so the way
        // goes round that side, and never through its opposite.
        private Vec3 AroundTheElbow(Vec3 a, Vec3 b, double e, Vec3 axis)
        {
            var natural = Across(Raised(axis), axis);
            if (natural.Length < 1e-6 || a.Length < 1e-6 || b.Length < 1e-6)
                return Vec3.Slerp(a, b, e);
            a = a.Normalized();
            b = b.Normalized();
            var turned = axis.Cross(natural);
            double Angle(Vec3 v) => Math.Atan2(v.Dot(turned), v.Dot(natural));
            double angle = Angle(a) + (Angle(b) - Angle(a)) * e;
            return natural * Math.Cos(angle) + turned * Math.Sin(angle);
        }

        // Where a `stay` keeps the hand: where the arm had it as the word began, in the room.
        private Vec3 StayHand(Seg seg)
        {
            if (solver._stayHands.TryGetValue(seg, out var kept))
                return kept;
            solver._staying.Add(seg);
            try
            {
                kept = solver.Pose(seg.T0, out _)[side == 1 ? Rig.LHand : Rig.RHand];
            }
            finally
            {
                solver._staying.Remove(seg);
            }
            solver._stayHands[seg] = kept;
            return kept;
        }
    }

    /// <summary>
    /// Where a leg's word puts the toe when it is sent to the floor (`side.floor`) or to the other leg (`otherKnee`,
    /// `otherAnkle`), as the ankle from the hip. <paramref name="mode"/>: 0 somewhere below (before the legs are solved:
    /// only to say the leg is off the floor), 1 on the floor or somewhere below (the other leg is not solved yet),
    /// 2 on the floor or at the other leg.
    /// </summary>
    private readonly struct ToePlace(int mode, Vec3 pelvis, CoreState c, int side, Vec3 otherKnee, Vec3 otherAnkle)
    {
        public static ToePlace Below => default;

        public Vec3 At(Seg seg) => mode == 0 || !seg.Floor && mode == 1 ? SomewhereBelow(seg) : seg.Floor ? ToeOnTheFloor(seg) : ToeAt(seg);

        // `side.floor`: the leg straight out its way, the foot pointed on along it, the toe on the
        // floor (a tendu). How far down it slopes follows from how high the hip is: the leg and the
        // foot together reach from the hip to the floor (DESIGN.md 85.5).
        private Vec3 ToeOnTheFloor(Seg seg)
        {
            var hip = pelvis + c.HipLeft * (Rig.HipHalf * side);
            var d = seg.Dir!;
            var way = c.Left * d[0] + c.Fwd * d[2];
            way = way.Length > 1e-6 ? way.Normalized() : c.Fwd;
            double leg = Rig.StraightLeg * Rig.Leg, reach = leg + Rig.FootLength;
            double sin = Math.Clamp((hip.Y - FloorToe) / reach, 0, 1), cos = Math.Sqrt(1 - sin * sin);
            if (seg.Bend is not > 0)
                return (way * cos - Vec3.Up * sin) * leg;
            // The knee bent (`back.floor.bent(60)`: the toe resting on the floor behind, DESIGN.md 127): the ankle as far
            // from the hip as that bend puts it, and as far down that way as brings the toe, on along the shin, to the
            // floor. The shin's way depends on where the ankle is: sought between level and straight down.
            double bent = seg.Bend.Value, length = Rig.Leg * Rig.BentShare(Rig.Thigh, Rig.Shin, bent);
            double footYaw = side == 1 ? c.LYaw : c.RYaw;
            var pole = seg.Pole is { } q ? c.Left * q[0] + Vec3.Up * q[1] + c.Fwd * q[2] : Rig.KneePole(Vec3.Left(footYaw), Vec3.Forward(footYaw), side);
            Vec3 AnkleAt(double angle) => (way * Math.Cos(angle) - Vec3.Up * Math.Sin(angle)) * length;
            double ToeHeight(double angle)
            {
                var ankle = hip + AnkleAt(angle);
                var (knee, reached) = TwoBone(hip, ankle, Rig.Thigh, Rig.Shin, pole);
                return (reached + (reached - knee).Normalized() * Rig.FootLength).Y;
            }
            // The floor is the place: a leg bent so far that its toe would hang above it bends as far as still reaches,
            // sloping no steeper than 70 degrees (the foot still out its way, not under the hip).
            double lo = 0, hi = 70 * Math.PI / 180;
            if (ToeHeight(hi) > FloorToe)
            {
                double less = 0, more = bent;
                for (int i = 0; i < 20; i++)
                {
                    bent = (less + more) / 2;
                    length = Rig.Leg * Rig.BentShare(Rig.Thigh, Rig.Shin, bent);
                    if (ToeHeight(hi) > FloorToe)
                        more = bent;
                    else
                        less = bent;
                }
                bent = less;
                length = Rig.Leg * Rig.BentShare(Rig.Thigh, Rig.Shin, bent);
                if (ToeHeight(hi) > FloorToe)
                    return AnkleAt(hi);   // too high even for the straight leg (on pointe): as near as it gets
            }
            for (int i = 0; i < 24; i++)
            {
                double mid = (lo + hi) / 2;
                if (ToeHeight(mid) > FloorToe)
                    lo = mid;
                else
                    hi = mid;
            }
            return AnkleAt(lo);
        }

        // The toe of the leg on `side` at the other leg's knee or ankle. The foot is pointed on along
        // the shin, so the ankle stands back from the place along the shin, and the shin depends on
        // where the ankle is: a few rounds of solving the leg find the two together.
        private Vec3 ToeAt(Seg seg)
        {
            var hip = pelvis + c.HipLeft * (Rig.HipHalf * side);
            double ahead = seg.Anchor!.EndsWith(".back") ? -0.06 : 0.06;
            var otherHip = pelvis - c.HipLeft * (Rig.HipHalf * side);
            var place = seg.Anchor.StartsWith("otherKnee") ? otherKnee + c.HipFwd * ahead
                // Half-way down the shin, and half-way down the thigh (thicker: further out from the bone). DESIGN.md 127.
                : seg.Anchor.StartsWith("otherShin") ? Vec3.Lerp(otherKnee, otherAnkle, 0.5) + c.HipFwd * ahead
                : seg.Anchor.StartsWith("otherThigh") ? Vec3.Lerp(otherHip, otherKnee, 0.5) + c.HipFwd * (ahead * 1.5)
                : otherAnkle + c.HipFwd * ahead + Vec3.Up * 0.05;
            double footYaw = side == 1 ? c.LYaw : c.RYaw;
            var pole = seg.Pole is { } q ? c.Left * q[0] + Vec3.Up * q[1] + c.Fwd * q[2] : Rig.KneePole(Vec3.Left(footYaw), Vec3.Forward(footYaw), side);
            var ankle = place + Vec3.Up * Rig.FootLength;
            for (int round = 0; round < 6; round++)
            {
                var (knee, reached) = TwoBone(hip, ankle, Rig.Thigh, Rig.Shin, pole);
                ankle = place - (reached - knee).Normalized() * Rig.FootLength;
            }
            return ankle - hip;
        }
    }

    /// <summary>How far a face goes up from square on its neck (the head back) and down (the chin to the chest), radians.</summary>
    private const double HeadBackLimit = 70 * Math.PI / 180, HeadDownLimit = 75 * Math.PI / 180;

    /// <summary>How far a head turns on the chest, side to side (DESIGN.md 149): as written up to HeadTurnFree, then less and
    /// less, never past HeadTurnMost; the eyes look the rest of the way.</summary>
    private const double HeadTurnFree = 40 * Math.PI / 180, HeadTurnMost = 55 * Math.PI / 180;

    /// <summary>
    /// A gaze turned no further on the chest than a neck turns (DESIGN.md 149), and the rest, which the eyes look (radians,
    /// to the dancer's left positive). Zundamon looking at Metan beside her turned her head 90 degrees on square shoulders,
    /// which no neck does (the user): a head goes some 50 degrees round, and the eyes, or the shoulders, take the rest. The
    /// turn is measured on the chest's own frame, so shoulders written round (`shoulders { left(40) }`) let the head look
    /// that much further. Up to HeadTurnFree it is as written; beyond, it comes ever closer to HeadTurnMost.
    /// </summary>
    private static (Vec3 Gaze, double Eyes) HeldTurn(Vec3 gaze, Vec3 up, Vec3 left, Vec3 fwd)
    {
        double along = gaze.Dot(up);
        var level = gaze - up * along;
        if (level.Length < 1e-6)
            return (gaze, 0);
        double yaw = Math.Atan2(level.Dot(left), level.Dot(fwd)), size = Math.Abs(yaw);
        if (size <= HeadTurnFree)
            return (gaze, 0);
        double span = HeadTurnMost - HeadTurnFree;
        // Sent round toward behind (a figure turning under a head that keeps looking one way), the head goes back to the
        // chest's way as it comes to straight behind, where left and right meet: held at HeadTurnMost on one side and on
        // the other, it whipped across in a frame (break-set: the head 112 degrees). From 120 degrees to 180 it goes over.
        double behind = Smooth(Math.Clamp((Math.PI - size) / (Math.PI / 3), 0, 1));
        double held = Math.Sign(yaw) * (HeadTurnFree + span * Math.Tanh((size - HeadTurnFree) / span)) * behind;
        var way = fwd * Math.Cos(held) + left * Math.Sin(held);
        return ((way * level.Length + up * along).Normalized(), yaw - held);
    }

    /// <summary>
    /// Where the eyes look, aside from where the face looks, at a moment: the turn the neck does not take (HeldTurn), in
    /// degrees to the dancer's left. For the preview, which turns a character's eyes (DESIGN.md 149).
    /// </summary>
    public double EyesAside(double t)
    {
        t = Clamp(t);
        var trunk = TrunkAt(t);
        var c = trunk.C;
        var gazeOf = new GazeOf(this, t, trunk.Head, Vec3.Up * c.Float, trunk.FaceLeft, trunk.Up, trunk.FaceFwd, c.Left, c.Fwd, trunk.Tipped);
        var gaze = Chain<Vec3, GazeOf>(_head, t, ref gazeOf).Normalized();
        return HeldTurn(gaze, trunk.Up, trunk.Left, trunk.Fwd).Eyes * 180 / Math.PI;
    }

    private Vec3[] PoseCore(double t, out PoseProblems problems)
    {
        problems = default;
        var trunk = TrunkAt(t);
        problems.ShouldersShort = trunk.Short;
        var c = trunk.C;
        Vec3 pelvis = trunk.Pelvis, chest = trunk.Chest, head = trunk.Head;
        Vec3 torsoUp = trunk.Up, torsoLeft = trunk.Left, torsoFwd = trunk.Fwd;
        Vec3 faceLeft = trunk.FaceLeft, faceFwd = trunk.FaceFwd;
        var lifted = Vec3.Up * c.Float;

        // Where the face looks, in the room. A written direction is measured as every part's is: from
        // the way the feet face, level (with `.body`, from the chest). A head nobody wrote looks
        // along the chest, so it bows with a bow; it is not turned with the shoulders.
        var gazeOf = new GazeOf(this, t, head, lifted, faceLeft, torsoUp, faceFwd, c.Left, c.Fwd, trunk.Tipped);
        var gaze = Chain<Vec3, GazeOf>(_head, t, ref gazeOf).Normalized();
        if (_alive && _head.Count == 0)
        {
            // An unwritten head is not fixed on the chest either (DESIGN.md 94): it wanders a few degrees
            // side to side, slower than the weight, nods with the breath, and looks up a little with raised arms.
            double up = (ArmRaise(_leftArm, t).Up + ArmRaise(_rightArm, t).Up) / 2;
            double yaw = 0.08 * Wave(t, _wander, 0.3), pitch = 0.025 * Wave(t, _breath, 0.25) + 0.07 * up;
            gaze = (gaze + faceLeft * yaw + Vec3.Up * pitch).Normalized();
        }
        else if (_alive && trunk.Tipped <= 0)
        {
            // A written head, where it holds, still nods with the breath and wanders a little (DESIGN.md 153), on top of its words.
            double yaw = 0.08 * Wave(t, _wander, 0.3), pitch = 0.025 * Wave(t, _breath, 0.25);
            gaze = (gaze + (faceLeft * yaw + Vec3.Up * pitch) * WrittenLife).Normalized();
        }
        // No further round on the chest than a neck turns; the eyes look the rest (EyesAside).
        // (Not on a body tipped onto the floor, whose chest's up lies along it: there is no side to side to measure.)
        if (trunk.Tipped < 1)
            gaze = Vec3.Slerp(gaze, HeldTurn(gaze, torsoUp, torsoLeft, torsoFwd).Gaze, 1 - trunk.Tipped);
        // Juggling, a ball thrown well above the head: the head tips back a little to follow it (the user; the eyes, which
        // the figure has not, follow the highest ball in the preview). Eased over a little time either side, so it does
        // not nod at every catch.
        if (Juggling is { } juggler && juggler.Weight(Seconds(t)) is var juggled && juggled > 0)
        {
            double sec0 = Seconds(t), middle = pelvis.Y + 0.15, back = 0, total = 0;
            for (int i = -6; i <= 6; i++)
            {
                double k = Math.Exp(-0.5 * (i / 3.0) * (i / 3.0));
                double above = juggler.HighestInAir(sec0 + i * HeadBackSoften / 3) is { } y ? middle + y - head.Y : 0;
                back += k * Smooth(Math.Clamp((above - HeadBackFrom) / (HeadBackFull - HeadBackFrom), 0, 1));
                total += k;
            }
            double lift = HeadBackMost * juggled * back / total;
            if (lift > 0)
            {
                var level = new Vec3(gaze.X, 0, gaze.Z);
                if (level.Length > 1e-6)
                {
                    double rise = Math.Min(Math.Asin(Math.Clamp(gaze.Y, -1, 1)) + lift, 1.2);
                    gaze = level.Normalized() * Math.Cos(rise) + Vec3.Up * Math.Sin(rise);
                }
            }
        }

        // A head goes back on its neck, and down onto the chest, only so far (HeadBackLimit, HeadDownLimit): a face sent
        // further — `fwd` in the room over a torso bowed level, or coming up from a headstand — looked along its own
        // neck and then out of the back of its head, and what is written of the bones turned the head half round in a
        // frame as it passed. Measured about the line of the ears; a head turned to the side is not held.
        {
            var along = head - chest;
            var front = along.Length > 1e-6 ? faceFwd - along.Normalized() * faceFwd.Dot(along.Normalized()) : default;
            if (front.Length > 1e-6)
            {
                Vec3 n = along.Normalized(), f = front.Normalized(), ears = n.Cross(f);
                double aside = gaze.Dot(ears), back = gaze.Dot(n), ahead = gaze.Dot(f), inPlane = Math.Sqrt(back * back + ahead * ahead);
                if (inPlane > 1e-6)
                {
                    double pitch = Math.Atan2(back, ahead), held = Math.Clamp(pitch, -HeadDownLimit, HeadBackLimit);
                    if (held != pitch)
                        gaze = (ears * aside + (f * Math.Cos(held) + n * Math.Sin(held)) * inPlane).Normalized();
                }
            }
        }

        // A tilt (`tilt(left(15))`) is the line of the eyes from level, in the room: the neck bends
        // sideways about the gaze until the ears' line is that far from level. Unwritten, the head sits
        // square on the neck, and the eyes lean as the torso leans; between the two the angle goes evenly.
        var neck = head - chest;
        var g = gaze;
        double Roll(Vec3 up)
        {
            var ears = up.Cross(g);
            return ears.Length < 1e-6 ? 0 : Math.Asin(Math.Clamp(-ears.Normalized().Dot(Vec3.Up), -1, 1));
        }
        double square = Roll(neck);
        var tiltOf = new TiltOf(square);
        double roll = Chain<double, TiltOf>(_head, t, ref tiltOf);
        if (Math.Abs(roll - square) > 1e-9 && neck.Cross(g).Length > 1e-6)
        {
            // Turn the neck about the gaze by the angle that brings the ears to the roll: the ears go
            // round with it, e(θ) = e0 cos θ + (g × e0) sin θ, and the roll is -asin(e · up).
            var e0 = neck.Cross(g).Normalized();
            double a = e0.Dot(Vec3.Up), b = g.Cross(e0).Dot(Vec3.Up), r = Math.Sqrt(a * a + b * b);
            if (r > 1e-6)
            {
                double phi = Math.Atan2(b, a), spread = Math.Acos(Math.Clamp(-Math.Sin(roll) / r, -1, 1));
                static double Wrap(double x) => Math.Atan2(Math.Sin(x), Math.Cos(x));
                double one = Wrap(phi + spread), other = Wrap(phi - spread);
                double theta = Math.Abs(one) < Math.Abs(other) ? one : other;
                double cos = Math.Cos(theta), sin = Math.Sin(theta);
                neck = neck * cos + g.Cross(neck) * sin + g * (g.Dot(neck) * (1 - cos));
                head = chest + neck;
            }
        }
        var nose = head + gaze * 0.12;

        var joints = new Vec3[Rig.Joints.Length];
        joints[Rig.Pelvis] = pelvis;
        joints[Rig.Waist] = trunk.Waist;
        joints[Rig.Chest] = chest;
        joints[Rig.Head] = head;
        joints[Rig.Nose] = nose;

        // Legs. A toe sent to the other leg (`otherKnee`, `otherAnkle`) goes where that leg is, so a leg with
        // such a word is solved again once the other one has been.
        bool offFeet = trunk.Off > 0;
        for (int side = 1; side >= -1; side -= 2)
        {
            if (offFeet)
                LegOff(side, new ToePlace(1, pelvis, c, side, default, default));
            else
                Leg(side, new ToePlace(1, pelvis, c, side, default, default), ref problems);
        }
        for (int side = 1; side >= -1; side -= 2)
        {
            bool sent = false;
            foreach (var seg in side == 1 ? _leftLeg : _rightLeg)
                sent |= seg.Kind == SegKinds.Anchor;
            if (sent)
            {
                int other = side == 1 ? Rig.RHip : Rig.LHip;
                if (offFeet)
                    LegOff(side, new ToePlace(2, pelvis, c, side, joints[other + 1], joints[other + 2]));
                else
                    Leg(side, new ToePlace(2, pelvis, c, side, joints[other + 1], joints[other + 2]), ref problems);
            }
        }

        // A leg off the feet (DESIGN.md 128): where what carries the weight has it — a foot still on the floor, a shin
        // kneeling on it, or free, as its row shapes it from where it lies by itself (on along the body; out in front of
        // a seat) — and between two of them on the way from one to the other.
        (Vec3 Ankle, Vec3 Pole, Vec3? ToeWay, bool Planted, double Point, double Shaped) LegOn(BaseSpan on, int side, ToePlace place)
        {
            bool isLeft = side == 1;
            var hip = pelvis + c.HipLeft * (Rig.HipHalf * side);
            double footYaw = isLeft ? c.LYaw : c.RYaw;
            var footFwd = Vec3.Forward(footYaw);
            if (on.Kind == Stand.Feet)
            {
                var floor = isLeft ? c.LPos : c.RPos;
                return (new Vec3(floor.X, Rig.AnkleHeight + (isLeft ? c.LLift : c.RLift) + c.Raise, floor.Z), Rig.KneePole(Vec3.Left(footYaw), footFwd, side), footFwd, true, 0, 0);
            }
            // (Level on the floor: the hips' own left and forward, kneeling and sitting.)
            Vec3 across = new Vec3(c.HipLeft.X, 0, c.HipLeft.Z), ahead = new Vec3(c.HipFwd.X, 0, c.HipFwd.Z);
            across = across.Length > 1e-6 ? across.Normalized() : c.Left;
            ahead = ahead.Length > 1e-6 ? ahead.Normalized() : c.Fwd;
            if (OnKnees(on.Kind))
            {
                var knee = on.Point + across * (Rig.HipHalf * side) + Vec3.Up * KneeOnFloor;
                if (on.Kind == "knees" || (on.Kind == "leftKnee") == isLeft)
                    return (knee - ahead * Rig.Shin + Vec3.Up * (AnkleOnFloor - KneeOnFloor), ahead - Vec3.Up * 0.4, -ahead, true, 0, 0);
                // The other foot stands in front, flat.
                var foot = on.Point + across * ((Rig.HipHalf + 0.03) * side) + ahead * 0.30;
                return (new Vec3(foot.X, Rig.AnkleHeight, foot.Z), ahead + Vec3.Up * 0.3, ahead, true, 0, 0);
            }
            Vec3 rest, pole;
            Vec3? toeWay = null;
            if (on.Kind == "seat")
            {
                var heel = hip + ahead * (Rig.Leg * 0.985);
                rest = new Vec3(heel.X, AnkleOnFloor, heel.Z) - hip;
                pole = Vec3.Up;
                toeWay = (Vec3.Up * 0.9 + ahead * 0.45).Normalized();
            }
            else
            {
                rest = -trunk.PelvisUp * (Rig.Leg * Rig.StraightLeg);
                pole = trunk.Fwd;
            }
            var (gesture, offset, bend, point) = LegShape(isLeft ? _leftLeg : _rightLeg, t, c.Left, c.Fwd, place, pole, (torsoLeft, torsoUp, torsoFwd), -trunk.PelvisUp);
            var reach = rest;
            if (gesture > 0 && offset.Length > 1e-6)
                reach = Vec3.Slerp(rest.Normalized(), offset.Normalized(), gesture) * (rest.Length + (offset.Length - rest.Length) * gesture);
            var ankle = hip + reach;
            if (gesture > 0 && bend is { } sent && sent.Length > 1e-6)
                pole = Vec3.Slerp(pole.Normalized(), sent.Normalized(), gesture);
            return (ankle, pole, toeWay, false, gesture > 0 ? point : 0, gesture);
        }

        void LegOff(int side, ToePlace place)
        {
            bool isLeft = side == 1;
            var hip = pelvis + c.HipLeft * (Rig.HipHalf * side);
            var b = LegOn(trunk.To, side, place);
            var a = trunk.Share >= 1 ? b : LegOn(trunk.From, side, place);
            // A foot (a knee) on the floor stays there while the body sets off, and is there before the body arrives.
            double w = trunk.Share;
            double share = a.Planted && !b.Planted ? Smooth(Math.Clamp((w - 0.25) / 0.75, 0, 1))
                : !a.Planted && b.Planted ? Smooth(Math.Clamp(w / 0.75, 0, 1))
                : Smooth(w);
            var ankle = Vec3.Lerp(a.Ankle, b.Ankle, share);
            // The floor stops a foot that is not standing on it.
            double lowest = Math.Min(AnkleOnFloor, Math.Min(a.Ankle.Y, b.Ankle.Y));
            if (ankle.Y < lowest)
                ankle = new Vec3(ankle.X, lowest, ankle.Z);
            var pole = a.Pole.Length < 1e-6 || b.Pole.Length < 1e-6 ? b.Pole : Vec3.Slerp(a.Pole.Normalized(), b.Pole.Normalized(), share);
            var (knee, reached) = TwoBone(hip, ankle, Rig.Thigh, Rig.Shin, pole);
            Vec3 Toe((Vec3 Ankle, Vec3 Pole, Vec3? ToeWay, bool Planted, double Point, double Shaped) leg)
            {
                var shin = (reached - knee).Normalized();
                // As its leg's row shapes it: pointed on along the shin, or flexed, on the side the body faces.
                var toe = reached + shin * Rig.FootLength;
                if (leg.Point < 0)
                {
                    var front = trunk.Fwd - shin * trunk.Fwd.Dot(shin);
                    if (front.Length > 1e-6)
                        toe = Vec3.Lerp(toe, reached + (front.Normalized() * Math.Cos(FlexedPast) + shin * Math.Sin(FlexedPast)) * Rig.FootLength, -leg.Point);
                }
                // As far as no row shapes the leg, the foot lies as what carries the weight has it (flat on the floor, toes up before a seat).
                if (leg.ToeWay is { } way)
                    toe = Vec3.Lerp(reached + way * Rig.FootLength, toe, leg.Shaped);
                // (A foot flat on the floor has its toes on it — as far under the ankle as they stand, when the ankle has
                // come up on the way off the floor — and no toe is under the floor.)
                if (leg.Planted && leg.ToeWay is { } flat)
                {
                    toe = new Vec3(toe.X, reached.Y - (Rig.AnkleHeight - FloorToe), toe.Z);
                    // Carried up off the floor (the body gone over onto the hands), it hangs from the ankle and then
                    // points on along the shin, as a foot in the air does: by how high the ankle has come.
                    double up = Smooth(Math.Clamp((reached.Y - Rig.AnkleHeight - 0.03) / 0.25, 0, 1));
                    if (up > 0)
                    {
                        var hangs = (flat * 0.35 - Vec3.Up).Normalized();
                        var hung = up < 0.5 ? Vec3.Slerp((toe - reached).Normalized(), hangs, up * 2) : Vec3.Slerp(hangs, shin, up * 2 - 1);
                        toe = reached + hung * Rig.FootLength;
                    }
                }
                return toe.Y < FloorToe ? new Vec3(toe.X, FloorToe, toe.Z) : toe;
            }
            // (The foot turns from the one to the other: between two toes that point opposite ways, a toe half-way
            // would be at the ankle, and pointed anywhere from one frame to the next.)
            Vec3 toeA = Toe(a) - reached, toeB = Toe(b) - reached;
            Vec3 toes;
            if (toeA.Length < 1e-6 || toeB.Length < 1e-6)
                toes = Vec3.Lerp(Toe(a), Toe(b), share);
            else
            {
                // Between two ways that are nearly opposite (a foot flat on the floor, and pointed back along it when the
                // body has gone down onto the hands) the shortest turn is any turn: which one it was changed from one
                // frame to the next, under the floor and then over the top (121 degrees in a frame). Such a foot goes
                // over its toes, as a person's does: the turn is taken down through the floor's side, and the ankle
                // comes up as far as keeps the toes on the floor. Up to 120 degrees apart it is the shortest turn itself.
                Vec3 from = toeA.Normalized(), to = toeB.Normalized();
                double length = toeA.Length + (toeB.Length - toeA.Length) * share;
                double opposite = Smooth(Math.Clamp((-from.Dot(to) - 0.5) / 0.5, 0, 1));
                Vec3 way;
                if (opposite <= 0)
                    way = Vec3.Slerp(from, to, share);
                else
                {
                    var middle = from + to - Vec3.Up * (2 * opposite);
                    middle = middle.Length < 1e-6 ? -Vec3.Up : middle.Normalized();
                    way = share < 0.5 ? Vec3.Slerp(from, middle, share * 2) : Vec3.Slerp(middle, to, share * 2 - 1);
                    double under = (FloorToe - (reached.Y + way.Y * length)) * opposite;
                    if (under > 0)
                        (knee, reached) = TwoBone(hip, new Vec3(reached.X, reached.Y + under, reached.Z), Rig.Thigh, Rig.Shin, pole);
                }
                toes = reached + way * length;
            }
            if (toes.Y < FloorToe)
                toes = new Vec3(toes.X, FloorToe, toes.Z);
            // A foot off the floor is turned on its ankle no further than an ankle goes (DESIGN.md 104), the foot its own length.
            if (toes.Y > FloorToe + 0.005 && (toes - reached).Length > 1e-6)
                toes = AnkleKept(knee, reached, reached + (toes - reached).Normalized() * Rig.FootLength);
            int first = isLeft ? Rig.LHip : Rig.RHip;
            joints[first] = hip;
            joints[first + 1] = knee;
            joints[first + 2] = reached;
            joints[first + 3] = toes;
        }

        void Leg(int side, ToePlace place, ref PoseProblems problems)
        {
            bool isLeft = side == 1;
            var hip = pelvis + c.HipLeft * (Rig.HipHalf * side);
            var floor = isLeft ? c.LPos : c.RPos;
            double lift = isLeft ? c.LLift : c.RLift;
            bool air = isLeft ? c.LAir : c.RAir;
            double otherLift = isLeft ? c.RLift : c.LLift;
            double otherGesture = isLeft ? c.GwR : c.GwL;

            // The knee bends the way its foot points: over the toes, turned out with them (unless the text sends it elsewhere).
            double footYaw = isLeft ? c.LYaw : c.RYaw;
            var footFwd = Vec3.Forward(footYaw);
            var kneePole = Rig.KneePole(Vec3.Left(footYaw), footFwd, side);
            var (gesture, offset, bend, point) = LegShape(isLeft ? _leftLeg : _rightLeg, t, c.Left, c.Fwd, place, kneePole, (torsoLeft, torsoUp, torsoFwd));

            var ankle = new Vec3(floor.X, Rig.AnkleHeight + lift + (air ? 0 : c.Raise), floor.Z);
            Vec3? onToes = null;   // where the toes stay while the heel comes up (a foot about to step)
            if (gesture > 0)
            {
                // The leg swings about the hip from the floor to its shape (and back): a straight leg
                // lowered from the front stays straight on the way down, as it does between two shapes.
                var onFloor = ankle;
                ankle = hip + LegSwing(ankle - hip, offset, gesture);
                // In the air of a jump both legs may take a shape (a split leap); standing, one leg carries the weight.
                bool flight = c.LAir && c.RAir;
                // On its way between the floor and a shape low by the standing foot (lifting to a coupé
                // behind, closing from it into fifth in front) the swing about the hip runs the foot
                // through the standing ankle. Seen from above it goes round it instead: the way turns
                // about the standing ankle the shorter way, and comes no nearer than its two ends.
                // Letting go, the floor end is where `steps` has the foot when the leg has let go (the
                // place it is in now would swing the way from one side round to the other as a step
                // sets out late in the word); lifting, it is where the foot stood.
                // Swung from a hip that sinks (a plié, the bend before a jump) the foot would go into the floor.
                if (ankle.Y < Rig.AnkleHeight)
                    ankle = new Vec3(ankle.X, Rig.AnkleHeight, ankle.Z);
                if (!flight && gesture < 1)
                {
                    var goal = onFloor;
                    if (FadeEnd(isLeft ? _leftLeg : _rightLeg, t) is { } end)
                    {
                        FootAt(isLeft ? _leftMoves : _rightMoves, isLeft ? _leftStart : _rightStart, 0, end, out var there, out _, out _, out _, out _);
                        goal = new Vec3(there.X, onFloor.Y, there.Z);
                    }
                    ankle = RoundTheStandingFoot(ankle, goal, hip + offset, isLeft ? c.RPos : c.LPos, gesture);
                }
                if (!flight && gesture > 0.5 && (otherLift > 0.01 || otherGesture > 0.5))
                    problems.BothFeetOff = isLeft ? Channels.LeftLeg : Channels.RightLeg;
            }
            else if (!air)
            {
                // A foot about to step, the body gone on past it: the heel comes up, the toes stay, and the
                // leg reaches its ankle there instead of bending (DESIGN.md 100). No higher than it must.
                double roll = isLeft ? c.LRoll : c.RRoll;
                double straight = Rig.Leg * Rig.StraightLeg;
                // Just before it leaves, the heel goes on up past what the reach needs, and the knee folds: a leg
                // pushing off is bent some 40° as its toes leave the floor (DESIGN.md 105; it left straight).
                // It begins before the heel may rise for the reach: the hips are as high as the leg behind reaches, and
                // waiting for that, the leg went quite straight (2°) the moment before it folded (DESIGN.md 106).
                // Only as the hip goes on past the foot: from the first step, the push would begin before the foot is
                // behind, and the heel jumped up as it came to be (7° of knee in a frame).
                double past = (hip.X - floor.X) * footFwd.X + (hip.Z - floor.Z) * footFwd.Z;
                double push = PushShare(isLeft ? _leftMoves : _rightMoves, t) * (1 - (isLeft ? c.GwL : c.GwR))
                    * Smooth(Math.Clamp((past - 0.05) / 0.1, 0, 1));
                bool reaching = (ankle - hip).Length > straight;
                if ((roll > 0 || push > 0) && c.Raise < 1e-6 && Behind(hip, floor, footFwd) && (reaching || push > 0))
                {
                    // From where the step has the foot (lifted, rolling through it): on about the toes.
                    double stepPitch = isLeft ? c.LPitch : c.RPitch;
                    double lo = 0, hi = reaching ? RollMost * roll : 0;
                    if (reaching && (RolledAnkle(floor, footFwd, hi, lift, stepPitch) - hip).Length <= straight)
                    {
                        for (int i = 0; i < 20; i++)
                        {
                            double mid = (lo + hi) / 2;
                            if ((RolledAnkle(floor, footFwd, mid, lift, stepPitch) - hip).Length > straight)
                                lo = mid;
                            else
                                hi = mid;
                        }
                    }
                    ankle = RolledAnkle(floor, footFwd, hi + PushMore * push, lift, stepPitch);
                    onToes = ToeOf(floor, footFwd, lift, stepPitch);
                }
                if ((ankle - hip).Length > Rig.Leg + 0.02)
                    problems.Overreach = true;
            }

            var (knee, reached) = TwoBone(hip, ankle, Rig.Thigh, Rig.Shin, bend is { } sent && sent.Length > 1e-6 ? sent : kneePole);
            bool offFloor = reached.Y > Rig.AnkleHeight + c.Raise + 0.005;
            // A gesturing leg has taken the foot over: the roll of a step fades as it does.
            double pitch = (isLeft ? c.LPitch : c.RPitch) * (1 - gesture);
            var toe = reached + footFwd * (Rig.FootLength * Math.Cos(pitch));
            toe = new Vec3(toe.X, offFloor ? Math.Max(0.02, reached.Y - ToeBelowAnkle + Rig.FootLength * Math.Sin(pitch)) : 0.02, toe.Z);
            if (onToes is { } ball)
                toe = ball;
            // A foot off the floor is turned on its ankle no further toward the shin than a person can pull it (DESIGN.md 104).
            // The step's roll says the foot's angle in the room; with the knee bent through the swing the shin leans
            // back, and toes up from level made the ankle 50° (a person's goes to some 90° with this foot, 100° in a swing).
            // A foot on its toes is held by the floor, until they leave it.
            if (offFloor && toe.Y > FloorToe + 0.005)
                toe = AnkleKept(knee, reached, toe);
            // In the air of a jump a leg in a shape points its foot too, as the one the steps carry does (DESIGN.md 90).
            if (gesture > 0 && c.LAir && c.RAir)
                point = Math.Max(point, Math.Clamp(-(isLeft ? c.LPitch : c.RPitch) / AirPoint, 0, 1));
            // A toe sent to the other leg: the foot pointed on along the shin.
            if (point > 0)
            {
                toe = Vec3.Lerp(toe, reached + (reached - knee).Normalized() * Rig.FootLength, point);
                // Sliding out to a tendu, a toe pointed along the shin would dip into the floor.
                if (toe.Y < FloorToe)
                    toe = new Vec3(toe.X, FloorToe, toe.Z);
            }
            else if (point < 0 && offFloor)
            {
                // A flexed foot (`flexed`, DESIGN.md 127): pulled up as far as an ankle goes, 100 degrees between the shin
                // and the foot (DESIGN.md 104: standing flat it is 109), on the side of the shin the foot faces.
                var shin = (reached - knee).Normalized();
                var ahead = footFwd - shin * footFwd.Dot(shin);
                if (ahead.Length < 1e-6)
                    ahead = c.Fwd - shin * c.Fwd.Dot(shin);
                if (ahead.Length > 1e-6)
                {
                    var flexed = reached + (ahead.Normalized() * Math.Cos(FlexedPast) + shin * Math.Sin(FlexedPast)) * Rig.FootLength;
                    toe = Vec3.Lerp(toe, flexed, -point);
                }
            }
            // On the tips of the toes (`pointe`): from demi-pointe up, the toes come in under the ankle, the foot upright.
            if (!offFloor && onToes is null && c.Raise > Rig.HighRise)
            {
                // (Not wholly under: a toe right below its ankle no longer says which way the foot is turned out, and
                // the bone turned 80 degrees in a frame as it got there. A few millimetres ahead keep it: under 2 degrees.)
                double under = Math.Clamp((c.Raise - Rig.HighRise) / (Rig.PointeRise - Rig.HighRise), 0, 0.97);
                toe = new Vec3(reached.X + (toe.X - reached.X) * (1 - under), toe.Y, reached.Z + (toe.Z - reached.Z) * (1 - under));
            }

            int first = isLeft ? Rig.LHip : Rig.RHip;
            joints[first] = hip;
            joints[first + 1] = knee;
            joints[first + 2] = reached;
            joints[first + 3] = toe;
        }

        // A mic (DESIGN.md 117): the hand that holds it, and with `mic both` the other one while singing.
        double micUp = _micPhrases.Count > 0 ? MicUp(t) : 0;
        // Juggling: both hands, while a pattern is thrown. The point the hands go round: before the belly, a little above the hips.
        double juggleSec = Seconds(t), juggleWeight = Juggling?.Weight(juggleSec) ?? 0;
        var juggleFwd = new Vec3(torsoFwd.X, 0, torsoFwd.Z);
        juggleFwd = juggleFwd.Length > 1e-6 ? juggleFwd.Normalized() : c.Fwd;
        // Mills' Mess keeps its balls in one plane before the body: measured from the way the feet face, not the chest,
        // which turns with the crossing arms.
        if (Juggling?.MillsAt(juggleSec) > 0)
            juggleFwd = c.Fwd;
        var juggleLeft = Vec3.Up.Cross(juggleFwd);
        var juggleOrigin = pelvis + Vec3.Up * 0.15 + juggleFwd * 0.30;
        // Leaning forward (a bow while the last balls come down), the hands go forward with the shoulders: left before the
        // pelvis, the shoulders came over them, a hand passed 0.17 m from its shoulder and the elbow leapt from outside to
        // inside in a frame (the upper arm turned 48 degrees). Not for the little a standing juggler's back moves.
        if (juggleWeight > 0)
        {
            double lean = ((trunk.Shoulder(1) + trunk.Shoulder(-1)) * 0.5 - pelvis).Dot(juggleFwd) - JuggleLeanFree;
            if (lean > 0)
                juggleOrigin += juggleFwd * (lean * lean / (lean + JuggleLeanFree));
        }
        // Mills' Mess: the hands' places are measured across from between the feet, not from the pelvis, which sways
        // from side to side (it took the throws in with it: the user, throw from further out).
        if (Juggling?.MillsAt(juggleSec) is { } millsOrigin && millsOrigin > 0)
            juggleOrigin += juggleLeft * (((c.LPos + c.RPos) * 0.5 - pelvis).Dot(juggleLeft) * millsOrigin);

        // Arms.
        for (int side = 1; side >= -1; side -= 2)
        {
            bool isLeft = side == 1;
            var shoulder = trunk.Shoulder(side);
            bool holdsMic = _dancer.Mic is { } micHand && (micHand == "left") == isLeft;
            bool helpsMic = _dancer.Mic == "both" && isLeft;

            // An arm nobody wrote swings against the legs while they walk (DESIGN.md 101): forward as the other
            // foot is ahead of the pelvis, back as it is behind, and only as much as the feet are moving. It is a
            // movement of a living body, so it goes with the rest of them (the tests of exact poses turn it off).
            double swing = 0;
            if (_alive)
            {
                // Half the stride between the feet where they stand or step, not the other ankle from the pelvis: the pelvis
                // goes on all the time, so that came forward with the quick swing of the foot and went back slowly with
                // the body passing over it (DESIGN.md 106). The feet take turns, so the arm takes as long each way.
                // Taken over a little time either side, as an arm is a pendulum: it does not stop at the end of its
                // swing while both feet are on the floor. The upper arm goes further back than forward.
                double ahead = 0;
                for (int k = -2; k <= 2; k++)
                    ahead += HalfStride(Clamp(t + k * ArmLag / 2 * PerSecond(t)), c.Fwd) / 5;
                if (!isLeft)
                    ahead = -ahead;
                swing = (Math.Clamp(ahead * SwingPerMetre, -SwingMost, SwingMost) - SwingBack) * (1 - FeetStill(t));
            }

            // Where the elbow points is decided at the poses the text names, and carried between
            // them with the arm. Read off the pole at every instant instead, it spins half a turn
            // in a frame when the hand passes the one direction that lies along the pole
            // (overhead and a little forward, on the way from `up` to `clap`). `@elbow(...)` sends it
            // its own way.
            var pole = Rig.ElbowPole(c.Left, c.Fwd, side);
            var armSegs = isLeft ? _leftArm : _rightArm;
            int going = armSegs.Count - 1;
            while (going >= 0 && !(armSegs[going].T0 <= t))
                going--;
            bool moving = going >= 0 && t < armSegs[going].T1;
            static bool Brow(Seg s) => s is { Kind: SegKinds.Anchor, Anchor: "forehead" };
            int came = going - 1;
            while (came >= 0 && armSegs[came].Kind == SegKinds.Hold)
                came--;
            _toForehead = moving && Brow(armSegs[going]);
            _fromForehead = moving && !_toForehead && armSegs[going].Kind != SegKinds.Hold && came >= 0 && Brow(armSegs[came]);
            // Where a hand rests on the thigh of its side, sitting: half-way along it, on top, a little to the outside.
            int thigh = isLeft ? Rig.LHip : Rig.RHip;
            var lap = c.Sit > 0 ? Vec3.Lerp(joints[thigh], joints[thigh + 1], 0.5) + Vec3.Up * 0.08 + c.HipLeft * (0.03 * side) : default;
            // A hand sent to the leg of its side (`thigh`, `knee`): on its front, half-way down the thigh, or on the knee.
            var legFront = Vec3.Up * 0.05 + c.HipFwd * 0.07;
            Vec3 onThigh = Vec3.Lerp(joints[thigh], joints[thigh + 1], 0.5) + legFront, onKnee = joints[thigh + 1] + legFront;
            var armOf = new ArmOf(this, t, side, shoulder, lifted, holdsMic, swing, pole, armSegs, c, pelvis, chest, head, gaze, neck, torsoUp, torsoLeft, torsoFwd, faceLeft, faceFwd, lap, onThigh, onKnee, trunk.Tipped);
            var (reach, bend) = Chain<(Vec3 Offset, Vec3 Bend), ArmOf>(armSegs, t, ref armOf);
            _toForehead = _fromForehead = false;
            int last = armSegs.Count - 1;
            while (last >= 0 && !(armSegs[last].T0 <= t + 1e-9))
                last--;
            if (last >= 0 && armSegs[last] is { Kind: SegKinds.Stay } staying && !_staying.Contains(staying)
                && reach.Length > Rig.UpperArm + Rig.Forearm + 0.01)
                problems.HandShort = isLeft ? Channels.LeftArm : Channels.RightArm;
            var hand = shoulder + reach;
            if (micUp > 0 && (holdsMic || helpsMic))
            {
                // At the mouth: the wrist under the chin and a little in front, so the mic in the fist rises to the
                // lips; the other hand of `mic both` lower on the handle. On the head as it is, so the mic goes with a
                // nod or a turn. The elbow down and out. Over the row's arm, as far as the mic is up.
                var neckUp = (head - chest).Normalized();
                var mouth = head + gaze * 0.09 + neckUp * 0.02;
                var wrist = holdsMic
                    ? mouth + gaze * 0.05 - neckUp * 0.15 + faceLeft * (0.03 * side)
                    : mouth + gaze * 0.06 - neckUp * 0.21 + faceLeft * (0.02 * side);
                hand = Vec3.Lerp(hand, wrist, micUp);
                var micPole = (-Vec3.Up + torsoLeft * (0.6 * side) - torsoFwd * 0.2).Normalized();
                bend = Vec3.Slerp(bend.Length < 1e-6 ? pole.Normalized() : bend.Normalized(), micPole, micUp);
            }
            if (juggleWeight > 0)
            {
                // Juggling (DESIGN.md 118): the hand goes round its small loop before the belly, the elbow down by the
                // side, the forearm forward. In the frame of the chest as it faces, level: the throws go up, whatever the lean.
                var local = Juggling!.Hand(isLeft ? 1 : 0, juggleSec);
                var wrist = juggleOrigin + juggleLeft * local.X + Vec3.Up * local.Y + juggleFwd * local.Z;
                // Never so far from the shoulder that the arm goes straight: the elbow stays bent some 40 degrees (the
                // user: going up with the ball, the arm turning about the elbow). A juggler's elbow is never locked.
                var reachOut = wrist - shoulder;
                // A penguin's arm is let out nearly straight (the user: the elbow straight at the catch), bent some 7 degrees
                // so that the way the elbow points, and the upper arm turned in with it, still holds.
                // How much of a penguin it is, over a little time either side, so the reach does not change in a frame where
                // the hand's way turns to or from one.
                double penguin = 0;
                for (int k = -4; k <= 4; k++)
                    penguin += Juggling!.StyleAt(isLeft ? 1 : 0, juggleSec + k * 0.03) == Juggling.Style.Penguin ? 1.0 / 9 : 0;
                // Fully straight round the catch: from a little before it, for the wrist to turn in, until the wrist has
                // turned back after it (DESIGN.md 118.19, 118.20).
                double held = Juggling!.PenguinHeld(isLeft ? 1 : 0, juggleSec);
                penguin = Math.Max(penguin, held);
                // Held in softly as it comes to the straight arm, not stopped there (the user: it jerked at the catch).
                var straight = SoftReach(reachOut, PenguinReachSoft, PenguinReach);
                wrist = shoulder + Vec3.Lerp(SoftReach(reachOut), straight, penguin);
                // The windmill's wheel (DESIGN.md 118.34): the elbow held from the shoulder as it is (the wheel is drawn for the
                // figure's shoulder standing square; the back's lean moves the shoulder), and the wrist going round from it,
                // not drawn in by the reach.
                var wheel = Juggling.Wheel(isLeft ? 1 : 0, juggleSec);
                Vec3 axle = default;
                if (wheel is { Held: true } wh)
                {
                    Vec3 Axes(Vec3 v) => juggleLeft * v.X + Vec3.Up * v.Y + juggleFwd * v.Z;
                    var squareShoulder = new Vec3(Math.Sign(wh.Elbow.X) * Rig.ShoulderHalf, Rig.Spine - Rig.ShoulderDrop - 0.15, -0.30);
                    axle = shoulder + Axes(wh.Elbow - squareShoulder);
                    wrist = Vec3.Lerp(wrist, axle + Axes(wh.Wrist - wh.Elbow), wh.Weight);
                }
                // Held straight, the arm goes out to its reach the way it points, wherever the hand's way is (the user: the
                // wrist cannot turn on a bent elbow, and before the catch the elbow was still straightening as it turned).
                if (held > 0 && (wrist - shoulder).Length > 1e-6)
                    wrist = Vec3.Lerp(wrist, shoulder + (wrist - shoulder).Normalized() * PenguinReach, held);
                // Clear of the hip round a penguin's catch (the user: swinging on from the catch, the hand went into the
                // hip): down by the hips and not out in front, the hand is kept PenguinHipClear out from the pelvis, the
                // arm swung out about the shoulder, as long as it was.
                double clear = Juggling!.PenguinClear(isLeft ? 1 : 0, juggleSec);
                if (clear > 0)
                {
                    var hipOut = trunk.C.HipLeft * side;
                    var hipFwd = Vec3.Up.Cross(trunk.C.HipLeft).Normalized() * -1;
                    if (hipFwd.Dot(trunk.Fwd) < 0)
                        hipFwd = hipFwd * -1;
                    var d = wrist - pelvis;
                    double outNow = d.Dot(hipOut), ahead = d.Dot(hipFwd), above = d.Y;
                    // As much as it is down by the hips (below the waist) and not in front of them (eased over 0.3 m each
                    // way, so it does not jump out in a frame as the hand comes down to the catch).
                    double where = Smooth(Math.Clamp((0.25 - above) / 0.3, 0, 1)) * Smooth(Math.Clamp((0.35 - ahead) / 0.3, 0, 1));
                    double push = (PenguinHipClear - outNow) * clear * where;
                    if (push > 0)
                    {
                        double length = (wrist - shoulder).Length;
                        var moved = wrist + hipOut * push - shoulder;
                        if (moved.Length > 1e-6)
                            wrist = shoulder + moved.Normalized() * length;
                    }
                }
                // The windmill's top arm, as the other hand throws from under it, draws its forearm in against the body (the
                // user: the hand pulled in, the forearm as if against the body), the ball it holds with it, so the ball from
                // under goes up in front of it.
                if (Juggling.WindmillPull(isLeft ? 1 : 0, juggleSec) is var drawIn && drawIn > 0)
                    wrist -= juggleFwd * (WindmillDrawIn * drawIn);
                hand = Vec3.Lerp(hand, wrist, juggleWeight);
                // The elbows down by the ribs and a little back, so the forearms point forward: out to the side they
                // turned the forearms in, and on a character with narrow shoulders the hands crossed the middle.
                // Rings: the elbows straight down by the ribs, a touch in, the upper arm not turned (the user: the shoulder turned in
                // looked wrong); with a ball a little back as well.
                // Clubs: the elbows open out to the side, so the hands catch well out (the user).
                // A trick holds the arm its own way (DESIGN.md 118.12): behind the back and under the leg the elbow goes out,
                // a penguin's arm hangs straight with the elbow back.
                var ownPole = Juggling.Prop switch
                {
                    "rings" => -Vec3.Up - juggleLeft * (0.05 * side) - juggleFwd * 0.15,
                    "clubs" => -Vec3.Up + juggleLeft * (0.6 * side) - juggleFwd * 0.15,
                    _ => -Vec3.Up + juggleLeft * (0.08 * side) - juggleFwd * 0.45,
                };
                // Behind the back and under the leg, as much as the hand's way is so over a little time either side (DESIGN.md
                // 118.31: taken at the moment, the elbow turned out and back in a frame each side of the throw, at 240-300 m/s²).
                double backShare = 0, underShare = 0;
                for (int k = -4; k <= 4; k++)
                {
                    var near = Juggling!.StyleAt(isLeft ? 1 : 0, juggleSec + k * TrickPoleStep);
                    backShare += near == Juggling.Style.Back ? 1.0 / 9 : 0;
                    underShare += near == Juggling.Style.Under ? 1.0 / 9 : 0;
                }
                var jugglePole = ownPole.Normalized();
                if (backShare > 0)
                    jugglePole = Vec3.Slerp(jugglePole, (-Vec3.Up * 0.3 + juggleLeft * (1.0 * side) - juggleFwd * 0.2).Normalized(), Smooth(backShare));
                if (underShare > 0)
                    jugglePole = Vec3.Slerp(jugglePole, (-Vec3.Up * 0.2 + juggleLeft * (1.0 * side) + juggleFwd * 0.1).Normalized(), Smooth(underShare));
                // A penguin's arm is turned in at the shoulder (the user: the shoulder put in): the elbow out to the side. As much
                // as it is a penguin's over a little time (above), so the elbow does not turn over in a frame (it swung the
                // forearm round at 1600 degrees a second).
                // Only as the arm comes out straight: bent (after the throw, the hand up before the chest) the elbow out to the
                // side stood out like a hand on the hip (the user's eye on the swing down to the catch).
                double straightness = Smooth(Math.Clamp(((wrist - shoulder).Length / (Rig.UpperArm + Rig.Forearm) - 0.8) / 0.15, 0, 1));
                if (penguin * straightness > 0)
                    jugglePole = Vec3.Slerp(jugglePole, (-Vec3.Up * 0.1 + juggleLeft * (1.0 * side) - juggleFwd * 0.2).Normalized(), penguin * straightness);
                // Mills' Mess: the elbow in toward the ribs, so the forearm swings out round the body from it rather than the
                // whole arm going to and fro (the user).
                double mills = Juggling.MillsAt(juggleSec);
                if (mills > 0)
                    jugglePole = Vec3.Slerp(jugglePole, (-Vec3.Up + juggleLeft * (MillsElbowOut * side) - juggleFwd * MillsElbowBack).Normalized(), mills);
                bend = Vec3.Slerp(bend.Length < 1e-6 ? pole.Normalized() : bend.Normalized(), jugglePole, juggleWeight);
                // And the elbow kept at one place side to side, under the shoulder, as far as the arm lets it: only the
                // forearm goes round (the user: the elbow's x fixed, the arm past it swung wide).
                if (mills > 0)
                    bend = Vec3.Slerp(bend, ElbowOut(shoulder, hand, Rig.UpperArm, Rig.Forearm, juggleLeft * side, MillsElbowSide, bend), mills * juggleWeight * MillsElbowHold);
                // Takeouts' swipe the same way: the elbow kept out on its own side while the forearm turns round it in to the
                // body (the user: the elbow's x moved too much; DESIGN.md 118.49).
                double swipe = Juggling.SwipeHold(isLeft ? 1 : 0, juggleSec);
                if (swipe > 0)
                    bend = Vec3.Slerp(bend, ElbowOut(shoulder, hand, Rig.UpperArm, Rig.Forearm, juggleLeft * side, SwipeElbowSide, bend), swipe * juggleWeight);
                // Takeouts' round: the forearm on an upright plane before the face (the user: wiping to and fro as in The Karate
                // Kid's training): the elbow below the hand, as far forward as it (less a little), not back by the ribs.
                double round = Juggling.RoundPlane(isLeft ? 1 : 0, juggleSec) * juggleWeight;
                if (round > 0)
                {
                    // (One way, not sought on the elbow's circle as ElbowOut does: with the swipe's and the throw's holds coming and
                    // going, two places on it came out about as good and the elbow leapt 20 cm from one to the other in a frame.)
                    // The elbow goes slowly out to its own side all through the round, never back in (the user: the shoulder
                    // looked to turn right round, not a person's; in, out and in again, the upper arm drew a circle): toward a
                    // place out from the shoulder by an amount that grows with the time through the round, below the hand and
                    // as far forward. The pole is to the nearest place on the elbow's circle, so it changes smoothly.
                    double through = Juggling.RoundThrough(isLeft ? 1 : 0, juggleSec);
                    double lateral = RoundElbowFrom + (RoundElbowTo - RoundElbowFrom) * through;
                    var outSide = juggleLeft * side;
                    var want = new Vec3(0, 0, 0) + outSide * (shoulder.Dot(outSide) + lateral)
                        + Vec3.Up * (hand.Y - Rig.Forearm) + juggleFwd * (hand.Dot(juggleFwd) - RoundElbowBehind);
                    // (Across: out from the shoulder; up: a forearm below the hand; forward: as far as the hand, a little less.)
                    var mid = (shoulder + hand) * 0.5;
                    var axisLine = (hand - shoulder).Normalized();
                    var toward = want - mid;
                    toward -= axisLine * toward.Dot(axisLine);
                    var planePole = toward.Length > 1e-6 ? toward.Normalized() : (-Vec3.Up + juggleFwd * RoundElbowAhead).Normalized();
                    bend = Vec3.Slerp(bend.Length < 1e-6 ? pole.Normalized() : bend.Normalized(), planePole, round);
                }
                // Takeouts' swipe and round with the elbow kept at one angle (the user: about 90-100 degrees, the shoulder turning
                // instead, the armpit opening and closing): the hand kept as far from the shoulder as that angle puts it, and the
                // elbow out to its own side and down, so the upper arm rises out from the body as the hand goes up and round, and
                // comes back in to the ribs as it comes down.
                // (Out round its own side and down to the throw from under, the elbow opens wide downward instead, the elbow
                // pointing down: kept bent there, the elbow stood up out to the side with the hand hanging below it; the user.)
                double low = Juggling.LowSwing(isLeft ? 1 : 0, juggleSec) * juggleWeight;
                double fixedArm = Juggling.TakeoutAt(juggleSec) * juggleWeight * (1 - low);
                if (fixedArm > 0 || low > 0)
                {
                    // The hand as far from the shoulder as the kept elbow puts it, or the opened one on the way down.
                    double Reach(double degrees) => Math.Sqrt(Rig.UpperArm * Rig.UpperArm + Rig.Forearm * Rig.Forearm
                        - 2 * Rig.UpperArm * Rig.Forearm * Math.Cos(degrees * Math.PI / 180));
                    var fromShoulder = hand - shoulder;
                    if (fromShoulder.Length > 1e-6)
                    {
                        double length = fromShoulder.Length;
                        length += (Reach(FixedElbowAngle) - length) * fixedArm;
                        length += Math.Max(0, Reach(LowElbowAngle) - length) * low;
                        var radial = shoulder + fromShoulder.Normalized() * length;
                        // Round the round, on the upright plane just before the body instead (the user: a slow circle, the
                        // forearm upright on that plane, the hand not far out from the body; pushed straight out from the
                        // shoulder it went forward too and swung out level at the forehead): the hand kept at the plane's
                        // depth and as far from the shoulder across it as makes that length, a circle round the shoulder.
                        double plane = Juggling.RoundPlane(isLeft ? 1 : 0, juggleSec) * juggleWeight;
                        if (plane > 0)
                        {
                            // (Round the top the way's own size, the elbow as it falls: kept at 95 degrees there too, the circle
                            // round the shoulder put the hand 0.87 m up, above the head, and swung it across at 4.7 m/s. Only
                            // opened wider on the way down.)
                            double depth = fromShoulder.Dot(juggleFwd);
                            var across = fromShoulder - juggleFwd * depth;
                            double own = fromShoulder.Length;
                            double wide = own + Math.Max(0, Reach(LowElbowAngle) - own) * low;
                            double r = Math.Sqrt(Math.Max(0, wide * wide - depth * depth));
                            if (across.Length > 1e-6)
                                radial = Vec3.Lerp(radial, shoulder + juggleFwd * depth + across.Normalized() * r, plane);
                        }
                        hand = radial;
                    }
                    // The elbow out and down (kept), or back, out and a little down (opened); steadied where that lies along the
                    // arm (the hand out at the shoulder's height, out and down is nearly the arm's own way, and the little left
                    // of it across the arm swung the elbow from below to behind in a frame).
                    var along = (hand - shoulder).Normalized();
                    var kept = SteadyPole(juggleLeft * (side * FixedElbowOut) - Vec3.Up, along, -juggleFwd);
                    // (Opened: out and down, and where that lies along the arm, forward, so the elbow comes out to the hand's
                    // depth and the forearm stays on the upright plane before the body as the hand comes down round the outside:
                    // the user. Back instead, the elbow went behind the body and the forearm leaned 35-70 degrees forward; one of
                    // the two ways across the arm on that plane, chosen by out, by down or between, turned over somewhere on the
                    // way and the elbow leapt.)
                    var opened = SteadyPole(juggleLeft * (side * LowElbowOut) - Vec3.Up * LowElbowDown + juggleFwd * LowElbowAhead, along, juggleFwd);
                    var now = bend.Length < 1e-6 ? pole.Normalized() : bend.Normalized();
                    // (All the way to the kept one as the takeouts have the arm, then on to the opened one as much as it opens:
                    // weighted the other way, half the juggling's own way, back by the ribs, was left in midway.)
                    double whole = Math.Min(1, fixedArm + low);
                    bend = Vec3.Slerp(now, kept, whole);
                    // Round the round on the upright plane and on down round the outside, the elbow toward a place a forearm
                    // straight below the hand (the user: the forearm upright on that plane, the hand's depth and the elbow's
                    // near; low down the arm hangs open): toward a place, not a way, so it moves smoothly (a way across the arm
                    // turned over to its other side wherever it came to lie along the arm, and the elbow leapt across in a frame).
                    double onPlane = Math.Max(Juggling.RoundPlane(isLeft ? 1 : 0, juggleSec) * juggleWeight, low / Math.Max(1e-9, fixedArm + low));
                    if (onPlane > 0)
                    {
                        var toward = hand - Vec3.Up * Rig.Forearm + juggleLeft * (side * ElbowAside(hand, shoulder, juggleLeft * side) * (1 - low)) - (shoulder + hand) * 0.5;
                        toward -= along * toward.Dot(along);
                        if (toward.Length > 1e-6)
                            bend = Vec3.Slerp(bend, toward.Normalized(), onPlane);
                        else
                            bend = Vec3.Slerp(bend, opened, onPlane);
                    }
                }
                // Takeouts' arc out past the face, the arm in its own shape (the user, 2026-11-24: the forearm upright, the wrist
                // as far forward as the elbow, the elbow kept at 90 degrees and not rising as the hand goes out; it did not do so
                // put by the hand's way): the upper arm a little below level, turning round the shoulder from forward and in
                // (before the face) to out on its own side; the forearm straight up from the elbow.
                var (arcWeight, arcTurn, arcOpen, arcLower) = Juggling.ArcOut(isLeft ? 1 : 0, juggleSec);
                arcWeight *= juggleWeight;
                if (arcWeight > 0)
                {
                    double turn = (ArcFrom + (ArcTo - ArcFrom) * arcTurn) * Math.PI / 180, drop = ArcDrop * Math.PI / 180;
                    var level = juggleFwd * Math.Cos(turn) + juggleLeft * (side * Math.Sin(turn));
                    var elbowAt = shoulder + level * (Rig.UpperArm * Math.Cos(drop)) - Vec3.Up * (Rig.UpperArm * Math.Sin(drop));
                    // (Out, the forearm opens out round the elbow toward the upper arm's own way, the elbow pointing down.)
                    double open = ArcOpen * arcOpen * Math.PI / 180;
                    var forearmWay = Vec3.Up * Math.Cos(open) + level * Math.Sin(open);
                    // (Round the shoulder, the way and the length each between the two: straight between them, the hand cut in
                    // toward the shoulder, 0.52 and 0.58 m out to 0.40, and the opened elbow folded to 80 degrees on the way down.)
                    var shaped = elbowAt + forearmWay * (Rig.Forearm - 0.002) - shoulder;
                    // (Giving way, the opened arm turns on down round the shoulder, out to down, on the upright plane.)
                    double lower = ArcLower * arcLower * Math.PI / 180;
                    if (lower > 0)
                    {
                        var axis = (juggleLeft * side).Cross(-Vec3.Up).Normalized();
                        Vec3 Turn(Vec3 v) => v * Math.Cos(lower) + axis.Cross(v) * Math.Sin(lower) + axis * (axis.Dot(v) * (1 - Math.Cos(lower)));
                        shaped = Turn(shaped);
                        elbowAt = shoulder + Turn(elbowAt - shoulder);
                    }
                    var ownWay = hand - shoulder;
                    if (ownWay.Length > 1e-6 && shaped.Length > 1e-6)
                        hand = shoulder + Vec3.Slerp(ownWay.Normalized(), shaped.Normalized(), arcWeight) * (ownWay.Length + (shaped.Length - ownWay.Length) * arcWeight);
                    // (The elbow toward its place in the arm's shape, or, as that gives way, toward the way down's place, a
                    // forearm below the hand and out: turned at once between the two, the elbow leapt up and down at 120-190.)
                    var below = hand - Vec3.Up * Rig.Forearm + juggleLeft * (side * ElbowAside(hand, shoulder, juggleLeft * side) * (1 - low));
                    var toward = Vec3.Lerp(below, elbowAt, arcWeight) - (shoulder + hand) * 0.5;
                    var along2 = (hand - shoulder).Normalized();
                    toward -= along2 * toward.Dot(along2);
                    if (toward.Length > 1e-6)
                        bend = Vec3.Slerp(bend.Length < 1e-6 ? pole.Normalized() : bend.Normalized(), toward.Normalized(), arcWeight);
                }
                // The windmill's wheel: the elbow held where the wheel's axle is (DESIGN.md 118.34).
                if (wheel is { Held: true } held2)
                {
                    var toward = axle - (shoulder + hand) * 0.5;
                    if (toward.Length > 1e-6)
                        bend = Vec3.Slerp(bend.Length < 1e-6 ? pole.Normalized() : bend.Normalized(), toward.Normalized(), held2.Weight * juggleWeight);
                }
            }
            if (offFeet)
            {
                // A hand that carries the weight is on the floor at its place (DESIGN.md 128): there before the body comes
                // over it, and still there as the body sets off from it. Both hands a shoulder's width apart, across the
                // way the body lies; one hand at the place itself.
                (bool Planted, Vec3 At) HandOn(BaseSpan on)
                {
                    if (on.Kind == "hands")
                    {
                        var across = new Vec3(trunk.Left.X, 0, trunk.Left.Z);
                        across = across.Length > 0.3 ? across.Normalized() : c.Left;
                        return (true, on.Point + across * (Rig.ShoulderHalf * side) + Vec3.Up * HandOnFloor);
                    }
                    return on.Kind == (isLeft ? "leftHand" : "rightHand") ? (true, on.Point + Vec3.Up * HandOnFloor) : (false, default);
                }
                var (plantedFrom, handFrom) = HandOn(trunk.From);
                var (plantedTo, handTo) = HandOn(trunk.To);
                double w = trunk.Share;
                double planted = plantedFrom && plantedTo ? 1
                    : plantedFrom ? 1 - Smooth(Math.Clamp((w - 0.4) / 0.6, 0, 1))
                    : plantedTo ? Smooth(Math.Clamp(w / 0.6, 0, 1))
                    : 0;
                if (planted > 0)
                {
                    hand = Vec3.Lerp(hand, plantedFrom && plantedTo ? Vec3.Lerp(handFrom, handTo, Smooth(w)) : plantedFrom ? handFrom : handTo, planted);
                    // The elbows bend back toward the feet and out, unless the arm's word points them (`elbow(…)`).
                    if (!(going >= 0 && armSegs[going].Pole is not null))
                    {
                        var elbows = (-trunk.Up * 0.6 - trunk.Fwd * 0.3 + trunk.Left * (0.5 * side)).Normalized();
                        bend = Vec3.Slerp(bend.Length < 1e-6 ? pole.Normalized() : bend.Normalized(), elbows, planted);
                    }
                }
                // The floor stops a hand.
                if (hand.Y < HandOnFloor)
                    hand = new Vec3(hand.X, HandOnFloor, hand.Z);
            }
            var (elbow, reachedHand) = TwoBone(shoulder, hand, Rig.UpperArm, Rig.Forearm, bend.Length < 1e-6 ? pole : bend);
            // Mills' Mess: the balls all the same distance in front of the body (the user: exactly). The ball lies past the
            // wrist along the forearm, and the forearm points differently crossed and uncrossed: the wrist is moved until
            // the palm, where the ball is, is at that distance (twice, the arm solved again each time). Only while it holds a
            // ball: empty, the hands are free to pass each other in front and behind.
            // (Not while the windmill's top arm draws its hand and the ball in with its elbow pulled back: DESIGN.md 118.33.)
            if (juggleWeight > 0 && Juggling!.MillsAt(juggleSec) * Juggling.HoldShare(isLeft ? 1 : 0, juggleSec) * (1 - Juggling.WindmillPull(isLeft ? 1 : 0, juggleSec)) * (1 - (Juggling.Wheel(isLeft ? 1 : 0, juggleSec)?.Weight ?? 0)) is var millsShare && millsShare > 0)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    var palm = reachedHand + (reachedHand - elbow).Normalized() * 0.085 + Vec3.Up * 0.04;
                    // From the feet, which stand still, not the pelvis, which sways a little as a living body does.
                    double off = MillsPlane - (palm - (c.LPos + c.RPos) * 0.5).Dot(juggleFwd);
                    hand += juggleFwd * (off * millsShare * juggleWeight);
                    var fromShoulder = hand - shoulder;
                    hand = shoulder + SoftReach(fromShoulder);
                    (elbow, reachedHand) = TwoBone(shoulder, hand, Rig.UpperArm, Rig.Forearm, bend.Length < 1e-6 ? pole : bend);
                }
            }

            int first = isLeft ? Rig.LShoulder : Rig.RShoulder;
            joints[first] = shoulder;
            joints[first + 1] = elbow;
            joints[first + 2] = reachedHand;
        }

        // Off the feet the hips are not level: what is written of the bones needs their own up (Skeleton.Rotations).
        if (offFeet)
        {
            problems.HipsUp = trunk.PelvisUp;
            problems.BothFeetOff = null;
            problems.Overreach = false;
        }
        // A lifted body is the same pose, higher: nothing in it stands on the floor.
        if (c.Float != 0)
        {
            for (int j = 0; j < joints.Length; j++)
                joints[j] += lifted;
            problems.Overreach = false;
        }
        return joints;
    }
}
