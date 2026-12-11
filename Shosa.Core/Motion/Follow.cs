using Shosa.Core.Semantics;

namespace Shosa.Core.Motion;

// ---- A body that moves as a person moves (DESIGN.md 153, Hanamichi's request 3): what the words say, as a hand-animated
// dance has it. Each part goes from word to word on its own eased way, and a body built of such ways moves as one
// piece and stops dead at every beat. A person winds up a little the other way before a big movement (anticipation),
// goes a little past where it stops and settles back (overshoot), and the root of a limb leads the end of it (the
// elbow before the hand; the head after the chest). All three are read off the pose a little before and a little
// after the moment, as the takeouts are softened (SoftenTakeoutArms): what a figure is at a moment still depends on the
// text and the moment alone. Nothing is chance, and a movement that is slow has almost none of it: it is made of the
// acceleration of the way, and a slow way has little.
internal sealed partial class FigureSolver
{
    // How each part follows (seconds): a lag (negative: it leads), the time over which its acceleration is read, and
    // how much of it is turned into winding up before and going past after.
    private readonly record struct Follow(double Lag, double Spread, double Snap);

    private static readonly Follow ChestFollow = new(0.05, 0.14, 0.6);
    private static readonly Follow ElbowFollow = new(-0.06, 0.12, 0.25);
    private static readonly Follow HandFollow = new(0, 0.14, 0.4);
    private static readonly Follow HeadFollow = new(0, 0.14, 0.4);

    /// <summary>
    /// The upper body is carried by the hips, and a body that the hips carry off to one side is left a little behind and
    /// then goes a little past where they stop (the weight going over from foot to foot): radians it leans back from the
    /// way the hips speed up, per m/s², the most it leans, and the seconds over which the speeding up is read.
    /// </summary>
    private const double SwayLean = 0.03, SwayMost = 0.12, SwaySpread = 0.15;

    /// <summary>Seconds over which an arm's follow fades in and out where its hand is held at a place (on the body, in another's hand, on a mic).</summary>
    private const double FollowFade = 0.25;

    /// <summary>How much the body follows: 0 not at all, 1 as Shosa has it (the score's `life`, with life on).</summary>
    private double _feel = 1;
    private int _fps = 30;
    private double _totalSeconds;
    private int _reachK;
    private double[]? _chestWeights, _elbowWeights, _handWeights, _headWeights, _swayWeights;
    /// <summary>What PoseCore found at each frame, kept for the frames around the next ones (FrameOf's frames).</summary>
    private Vec3[]?[] _rawOf = [];

    private void SetUpFollow(MotionIr ir)
    {
        _fps = Math.Max(1, ir.Fps);
        _feel = Solver.LifeOn && Solver.FollowOn ? Math.Max(0, ir.Life) : 0;
        _totalSeconds = TempoMap.Seconds(_tempos, _length);
        if (_feel <= 0)
            return;
        double step = 1.0 / _fps;
        double widest = 0;
        foreach (var f in new[] { ChestFollow, ElbowFollow, HandFollow, HeadFollow })
            widest = Math.Max(widest, 3.5 * f.Spread + Math.Abs(f.Lag) * _feel);
        _reachK = (int)Math.Ceiling(Math.Max(Math.Max(widest, 3.5 * SwaySpread), FollowFade) / step);
        _chestWeights = Weights(ChestFollow);
        _elbowWeights = Weights(ElbowFollow);
        _handWeights = Weights(HandFollow);
        _headWeights = Weights(HeadFollow);
        _swayWeights = Accel(0, SwaySpread);

        // The weights of the samples k = -K..K, k frames of time from the moment: the part where it was `lag` ago
        // (between two samples, shared), less Snap × spread² × its acceleration there (Accel): a part that keeps still,
        // or moves evenly, is where it was.
        double[] Weights(Follow f)
        {
            int n = 2 * _reachK + 1;
            var w = new double[n];
            double lag = f.Lag * _feel, at = -lag / step + _reachK;
            int lo = (int)Math.Floor(at);
            double share = at - lo;
            if (lo >= 0 && lo < n)
                w[lo] += 1 - share;
            if (lo + 1 >= 0 && lo + 1 < n)
                w[lo + 1] += share;
            var d = Accel(lag, f.Spread);
            double snap = f.Snap * _feel * f.Spread * f.Spread;
            for (int i = 0; i < n; i++)
                w[i] -= snap * d[i];
            return w;
        }

        // The weights that read the acceleration `lag` ago, with a Gaussian's second derivative over `sigma`: made so that
        // they sum to nothing, have no first moment about the lag, and a second moment of 2 (they read x'' exactly from a parabola).
        double[] Accel(double lag, double sigma)
        {
            int n = 2 * _reachK + 1;
            var d = new double[n];
            for (int i = 0; i < n; i++)
            {
                double tau = (i - _reachK) * step + lag;
                d[i] = Math.Exp(-0.5 * tau * tau / (sigma * sigma)) * (tau * tau / (sigma * sigma) - 1);
            }
            double mean = d.Average();
            for (int i = 0; i < n; i++)
                d[i] -= mean;
            double m1 = 0, m0x = 0;
            for (int i = 0; i < n; i++)
            {
                double tau = (i - _reachK) * step + lag;
                m1 += d[i] * tau;
                m0x += tau * tau;
            }
            double m2 = 0;
            for (int i = 0; i < n; i++)
            {
                double tau = (i - _reachK) * step + lag;
                d[i] -= m1 * tau / m0x;
                m2 += d[i] * tau * tau / 2;
            }
            for (int i = 0; i < n; i++)
                d[i] /= m2;
            return d;
        }
    }

    private void FollowFrames(int frames)
    {
        _rawOf = _feel > 0 ? new Vec3[frames][] : [];
        _rawProblems = _feel > 0 ? new PoseProblems[frames] : [];
        _sampleOf = _feel > 0 ? new Sample[frames] : [];
        _sampleHas = _feel > 0 ? new bool[frames] : [];
    }

    private PoseProblems[] _rawProblems = [];

    /// <summary>PoseCore at t, kept when t is a frame and the body follows (the frames around it read it again). A new array either way.</summary>
    private Vec3[] RawPose(double t, out PoseProblems problems)
    {
        int frame = _rawOf.Length > 0 ? FrameOf(t) : -1;
        if (frame < 0)
            return PoseCore(t, out problems);
        if (_rawOf[frame] is null)
        {
            _rawOf[frame] = PoseCore(t, out var found);
            _rawProblems[frame] = found;
        }
        problems = _rawProblems[frame];
        return (Vec3[])_rawOf[frame]!.Clone();
    }

    /// <summary>What the follow reads of a pose: the chest's turn and the places on it, and what holds the parts.</summary>
    private readonly record struct Sample(Quat Chest, Quat OnHips, Vec3 LHand, Vec3 LElbow, Vec3 RHand, Vec3 RElbow, Vec3 Nose, Vec3 Pelvis, bool OffFeet, bool LHeld, bool RHeld);

    private Sample[] _sampleOf = [];
    private bool[] _sampleHas = [];

    private Sample SampleOf(Vec3[] p, double beat)
    {
        var chest = ChestFrame(p);
        var inverse = chest.Inverse;
        return new Sample(chest, PelvisFrame(p).Inverse * chest,
            inverse.Rotate(p[Rig.LHand] - p[Rig.LShoulder]), inverse.Rotate(p[Rig.LElbow] - p[Rig.LShoulder]),
            inverse.Rotate(p[Rig.RHand] - p[Rig.RShoulder]), inverse.Rotate(p[Rig.RElbow] - p[Rig.RShoulder]),
            inverse.Rotate(p[Rig.Nose] - p[Rig.Head]), p[Rig.Pelvis],
            OffTheFeetAt(beat), HandHeldAt(1, beat), HandHeldAt(-1, beat));
    }

    /// <summary>The k-th sample from t (k frames of time later: earlier for k &lt; 0); from a frame, the frame k on, as it is kept.</summary>
    private Sample SampleAt(double t, int frame, int k)
    {
        if (frame >= 0 && _frameBeats is { } beats)
        {
            int f = frame + k;
            if (!_loop)
                f = Math.Clamp(f, 0, beats.Length - 1);
            if ((uint)f < (uint)beats.Length)
            {
                if (!_sampleHas[f])
                {
                    if (_rawOf[f] is null)
                    {
                        _rawOf[f] = PoseCore(beats[f], out var found);
                        _rawProblems[f] = found;
                    }
                    _sampleOf[f] = SampleOf(_rawOf[f]!, beats[f]);
                    _sampleHas[f] = true;
                }
                return _sampleOf[f];
            }
        }
        double s = Seconds(t) + (double)k / _fps;
        s = _loop && _totalSeconds > 0 ? ((s % _totalSeconds) + _totalSeconds) % _totalSeconds : Math.Clamp(s, 0, _totalSeconds);
        double beat = TempoMap.Beat(_tempos, s);
        return SampleOf(PoseCore(beat, out _), beat);
    }

    /// <summary>Whether an arm's hand is held at a place at t: on the body, in another's hand, kept in the room, on the floor, or at the mic.</summary>
    private bool HandHeldAt(int side, double t)
    {
        var arm = ArmRow(side);
        int i = -1;
        for (int j = 0; j < arm.Count && arm[j].T0 <= t; j++)
            i = j;
        while (i >= 0 && arm[i].Kind == SegKinds.Hold)
            i--;
        if (i >= 0 && (arm[i].Kind is SegKinds.Anchor or SegKinds.Reach or SegKinds.Stay || arm[i].Floor))
            return true;
        // Sitting, an arm that hangs (unwritten, or `down`) rests its hand on the thigh.
        if (_sits && SitAt(t).Share > 0 && (i < 0 || arm[i] is { Dir: [_, < -0.9999, _], Bend: null, Pole: null }))
            return true;
        if (_dancer.Mic is { } mic && (mic == "both" || mic == (side == 1 ? "left" : "right")) && MicUp(t) > 0)
            return true;
        return false;
    }

    private static Quat ChestFrame(Vec3[] p)
    {
        var up = (p[Rig.Chest] - p[Rig.Waist]).Normalized();
        var left = p[Rig.LShoulder] - p[Rig.RShoulder];
        left -= up * left.Dot(up);
        if (left.Length < 1e-6)
            return Quat.Identity;
        left = left.Normalized();
        return Quat.FromBasis(left, up, left.Cross(up));
    }

    private static Quat PelvisFrame(Vec3[] p)
    {
        var up = (p[Rig.Waist] - p[Rig.Pelvis]).Normalized();
        var left = p[Rig.LHip] - p[Rig.RHip];
        left -= up * left.Dot(up);
        if (left.Length < 1e-6)
            return Quat.Identity;
        left = left.Normalized();
        return Quat.FromBasis(left, up, left.Cross(up));
    }

    private static Vec3 Log(Quat q)
    {
        if (q.W < 0)
            q = new Quat(-q.X, -q.Y, -q.Z, -q.W);
        var v = new Vec3(q.X, q.Y, q.Z);
        double s = v.Length;
        if (s < 1e-12)
            return v * 2;
        return v * (2 * Math.Atan2(s, q.W) / s);
    }

    private static Quat Exp(Vec3 v)
    {
        double angle = v.Length;
        if (angle < 1e-12)
            return Quat.Identity;
        var axis = v * (Math.Sin(angle / 2) / angle);
        return new Quat(axis.X, axis.Y, axis.Z, Math.Cos(angle / 2));
    }

    /// <summary>
    /// The pose PoseCore found at t, followed through (see above): the chest from the hips, the head and the arms from the
    /// chest. The legs and the hips are as they were: the feet are where the steps put them. A new array.
    /// </summary>
    private Vec3[] Followed(double t, Vec3[] pose)
    {
        var result = (Vec3[])pose.Clone();
        if (_feel <= 0 || _chestWeights is null)
            return result;
        int frame = FrameOf(t), k0 = _reachK, n = 2 * k0 + 1;
        var all = new Sample[n];
        for (int i = 0; i < n; i++)
            all[i] = i == k0 && frame < 0 ? SampleOf(pose, t) : SampleAt(t, frame, i - k0);

        // Off the feet (on the hands, the head, the back), the body is carried by more than the feet: nothing follows.
        // Faded in and out over the samples either side, as a held hand is. So is an arm whose hand is held at a place.
        double nearestOff = double.MaxValue, nearestLeft = double.MaxValue, nearestRight = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            double away = Math.Abs(i - k0) / (double)_fps;
            if (all[i].OffFeet)
                nearestOff = Math.Min(nearestOff, away);
            if (all[i].LHeld)
                nearestLeft = Math.Min(nearestLeft, away);
            if (all[i].RHeld)
                nearestRight = Math.Min(nearestRight, away);
        }
        double whole = Fade(nearestOff);
        if (whole <= 0)
            return result;

        var center = all[k0];
        var q0 = center.Chest;
        var q0Inverse = q0.Inverse;

        // The chest: about the waist, on the hips, from where it was on them a little before, winding up and going past.
        // (On the hips: a body that turns round, turns round whole. Measured in the room, a chest a twentieth of a second
        // behind a spin was 30° behind it, and the arms were swung round with it.)
        var turn = default(Vec3);
        var onHips0Inverse = center.OnHips.Inverse;
        for (int i = 0; i < n; i++)
            turn += Log(onHips0Inverse * all[i].OnHips) * _chestWeights[i];
        var chest = q0 * Exp(turn * whole);
        // Carried off to a side by the hips, the upper body is left a little behind, and goes a little past where they stop.
        {
            var speedsUp = default(Vec3);
            for (int i = 0; i < n; i++)
                speedsUp += all[i].Pelvis * _swayWeights![i];
            speedsUp = new Vec3(speedsUp.X, 0, speedsUp.Z);
            double lean = Math.Min(SwayMost, SwayLean * _feel * speedsUp.Length) * whole;
            if (lean > 1e-6)
                chest = Exp(speedsUp.Cross(Vec3.Up).Normalized() * lean) * chest;
        }
        var delta = chest * q0Inverse;
        var waist = pose[Rig.Waist];
        foreach (int j in FollowsChest)
            result[j] = waist + delta.Rotate(pose[j] - waist);

        // The head: its own turns on the chest.
        {
            var nose = default(Vec3);
            for (int i = 0; i < n; i++)
                nose += all[i].Nose * _headWeights![i];
            var local = Vec3.Lerp(center.Nose, nose, whole);
            double length = (pose[Rig.Nose] - pose[Rig.Head]).Length;
            result[Rig.Nose] = result[Rig.Head] + chest.Rotate(local.Normalized()) * length;
        }

        // The arms: the hand on the chest winds up and goes past; the elbow leads it. Not while the hand is held at a
        // place, nor while it juggles: there the hand stays where PoseCore put it, and the elbow is found again for it.
        for (int side = 1; side >= -1; side -= 2)
        {
            int shoulder = side == 1 ? Rig.LShoulder : Rig.RShoulder, elbow = shoulder + 1, hand = shoulder + 2;
            double free = Juggling is null ? whole * Fade(side == 1 ? nearestLeft : nearestRight) : 0;
            Vec3 s = result[shoulder];
            Vec3 heldHand = pose[hand], heldPole = pose[elbow] - pose[shoulder];
            Vec3 target = heldHand, pole = heldPole;
            if (free > 0)
            {
                // (The way the hand is from the shoulder and how far, each on its own: the points of a way round the shoulder
                // added up lie off it, and the hand of an arm a little bent was sent out past the arm's length, and the arm
                // went straight.)
                Vec3 h = default, e = default;
                double far = 0;
                for (int i = 0; i < n; i++)
                {
                    var there = side == 1 ? all[i].LHand : all[i].RHand;
                    h += there * _handWeights![i];
                    far += there.Length * _handWeights[i];
                    e += (side == 1 ? all[i].LElbow : all[i].RElbow) * _elbowWeights![i];
                }
                h = h.Normalized() * far;
                var carried = s + chest.Rotate(side == 1 ? center.LHand : center.RHand);
                target = Vec3.Lerp(Vec3.Lerp(heldHand, carried, free), s + chest.Rotate(h), free);
                pole = Vec3.Lerp(heldPole, chest.Rotate(e), free);
            }
            else if (delta.W > 1 - 1e-12)
            {
                continue;
            }
            var (mid, end) = TwoBone(s, target, Rig.UpperArm, Rig.Forearm, pole);
            result[elbow] = mid;
            result[hand] = end;
        }
        return result;
    }

    /// <summary>Degrees an arm sent in a direction keeps bent at the elbow where it says nothing of bending, with life (DESIGN.md 153).</summary>
    private const double SoftElbow = 12;

    /// <summary>
    /// How much of its length an arm sent in a direction reaches where it says nothing of bending: nearly all of it (the
    /// elbow 5° bent), and with life the elbow kept a little bent (SoftElbow): a person does not lock the arm out.
    /// </summary>
    private double StraightArm => _feel <= 0 ? 0.999 : Math.Min(0.999, Rig.BentShare(Rig.UpperArm, Rig.Forearm, SoftElbow * Math.Min(1, _feel)));

    /// <summary>The most a word sent in a direction is turned aside, said again (radians: about 4°).</summary>
    private const double VaryMost = 0.07;

    /// <summary>
    /// A word said again is not said the same way twice (DESIGN.md 153): a direction an arm is sent in is turned a little
    /// aside, each time differently, by what the dancer, the word and the beat it comes on make of it. No chance: the same
    /// text moves the same way every time, and two dancers dancing the same move do not move as one.
    /// </summary>
    private Vec3 Varied(Seg seg, Vec3 way)
    {
        if (_feel <= 0)
            return way;
        double length = way.Length;
        if (length < 1e-9)
            return way;
        var dir = way * (1 / length);
        uint hash = 2166136261;
        foreach (char ch in _dancer.Id)
            hash = (hash ^ ch) * 16777619;
        foreach (long part in new[] { (long)Math.Round(seg.At * 960), seg.Src })
            for (int b = 0; b < 8; b++)
                hash = (hash ^ (uint)((part >> (8 * b)) & 0xff)) * 16777619;
        hash ^= hash >> 15;
        hash *= 0x2c1b3c6d;
        hash ^= hash >> 12;
        hash *= 0x297a2d39;
        hash ^= hash >> 15;
        double u = (hash & 0xffff) / 32767.5 - 1, v = (hash >> 16) / 32767.5 - 1;
        var across = Math.Abs(dir.Y) < 0.9 ? Vec3.Up.Cross(dir).Normalized() : new Vec3(1, 0, 0).Cross(dir).Normalized();
        var other = dir.Cross(across);
        return (dir + (across * u + other * v) * (VaryMost * Math.Min(1, _feel))).Normalized() * length;
    }

    private static readonly int[] FollowsChest = [Rig.Chest, Rig.Head, Rig.Nose, Rig.LShoulder, Rig.LElbow, Rig.LHand, Rig.RShoulder, Rig.RElbow, Rig.RHand];

    /// <summary>1 where nothing within FollowFade holds the part, rising evenly from 0 at a moment that does (seconds away).</summary>
    private static double Fade(double nearest) => nearest >= FollowFade ? 1 : Smooth(nearest / FollowFade);

}
