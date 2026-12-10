using Shosa.Core;
using Shosa.Core.Motion;
using Shosa.Core.Syntax;

namespace Shosa.Tests;

/// <summary>A body that follows through (DESIGN.md 153): winding up before a big movement, going past where it stops, the root before the end.</summary>
public class FollowTests
{
    private static MotionClip Solve(string text, bool follow = true)
    {
        using var on = Solver.Life(true);
        using var through = Solver.Follow(follow);
        var compilation = ShosaCompilation.Compile(text);
        Assert.Empty(compilation.Diagnostics);
        return compilation.Clip;
    }

    private static Vec3 At(MotionClip clip, int frame, int joint) => clip.Figures[0].Joint(frame, joint);

    private const string Before = "tempo 120\ntime 4/4\n";

    [Fact]
    public void A_big_arm_movement_winds_up_goes_past_and_settles_where_the_word_puts_it()
    {
        // The right arm from hanging to up and out in one beat (beats 2 to 3 = 1 to 1.5 s: the way to a word is the word
        // before's time), then held.
        string text = Samples.Solo("    rightArm { down:2 down:1 side.up(50):1 then:4 }", Before);
        var with = Solve(text);
        var without = Solve(text, follow: false);
        int fps = with.Fps;
        double Apart(int f) => (At(with, f, Rig.RHand) - At(without, f, Rig.RHand)).Length;
        double Up(MotionClip clip, int f) => At(clip, f, Rig.RHand).Y - At(clip, f, Rig.RShoulder).Y;
        // Before it goes the hand winds up the other way (in, against the way it sets out), and as it arrives it goes past (higher).
        var sets = (At(without, (int)(1.15 * fps), Rig.RHand) - At(without, fps, Rig.RHand)).Normalized();
        Assert.True(Enumerable.Range((int)(0.6 * fps), (int)(0.4 * fps)).Any(f => (At(with, f, Rig.RHand) - At(without, f, Rig.RHand)).Dot(sets) < -0.01), "no winding up");
        Assert.True(Enumerable.Range((int)(1.3 * fps), (int)(0.4 * fps)).Any(f => Up(with, f) > Up(with, (int)(3.5 * fps)) + 0.01), "it does not go past");
        // Not far: a few centimetres (and the word itself is said a little aside, the elbow kept a little bent).
        Assert.True(Enumerable.Range(0, with.Figures[0].Frames.Count).Max(Apart) < 0.12);
        // And it settles: from half a second after the word it keeps still on the chest, as the word holds it.
        Vec3 OnChest(int f) => At(with, f, Rig.RHand) - At(with, f, Rig.RShoulder);
        for (int f = (int)(2.2 * fps); f < (int)(3.5 * fps); f++)
            Assert.True((OnChest(f) - OnChest((int)(3.5 * fps))).Length < 0.01, $"frame {f}: still moving");
    }

    [Fact]
    public void A_hand_held_at_a_place_stays_there()
    {
        // Clapping (the hands at the chest) and a hand on the hip: where the words put them, follow or not.
        string text = Samples.Solo("    arms { side:2 clap:1 side:1 clap:1 then:3 }\n    leftArm { skip:8 hip:2 then:6 }\n    rightArm { skip:16 }", Before);
        var with = Solve(text);
        var without = Solve(text, follow: false);
        foreach (double beat in new[] { 2.0, 4.0, 5.0, 6.0 })
        {
            int f = (int)Math.Round(with.FrameAt(beat));
            Assert.True((At(with, f, Rig.LHand) - At(without, f, Rig.LHand)).Length < 0.005, $"beat {beat}: the left hand moved");
            Assert.True((At(with, f, Rig.RHand) - At(without, f, Rig.RHand)).Length < 0.005, $"beat {beat}: the right hand moved");
        }
        int hip = (int)Math.Round(with.FrameAt(12));
        Assert.True((At(with, hip, Rig.LHand) - At(without, hip, Rig.LHand)).Length < 0.005, "the hand on the hip moved");
    }

    [Fact]
    public void Life_0_percent_adds_nothing_to_the_words()
    {
        string tracks = "    rightArm { down:2 side.up(50):1 then:5 }";
        var none = Solve(Samples.Solo(tracks, Before + "life 0%\n"));
        MotionClip plain;
        using (Solver.Life(false))
            plain = ShosaCompilation.Compile(Samples.Solo(tracks, Before)).Clip;
        for (int f = 0; f < none.Figures[0].Frames.Count; f++)
            foreach (int joint in new[] { Rig.RHand, Rig.Nose, Rig.Chest, Rig.Pelvis })
                Assert.True((At(none, f, joint) - At(plain, f, joint)).Length < 1e-6, $"frame {f}, joint {joint}");
        // Half as much: the hand goes past by about half as far.
        // (Each against the same life without following through: the breath is half as much too.)
        double Most(string header)
        {
            var with = Solve(Samples.Solo(tracks, Before + header));
            var without = Solve(Samples.Solo(tracks, Before + header), follow: false);
            return Enumerable.Range(0, with.Figures[0].Frames.Count).Max(f => (At(with, f, Rig.RHand) - At(without, f, Rig.RHand)).Length);
        }
        Assert.InRange(Most("life 50%\n") / Most(""), 0.3, 0.7);
    }

    [Fact]
    public void What_is_too_fast_is_judged_on_the_words()
    {
        // The fighter's quick jab: Shosa's going past would make it 10 m/s, and that is not the writer's to fix.
        using var on = Solver.Life(true);
        var with = Samples.Compile("fighter").Diagnostics.Select(d => d.Code + d.Message).ToList();
        List<string> without;
        using (Solver.Follow(false))
            without = Samples.Compile("fighter").Diagnostics.Select(d => d.Code + d.Message).ToList();
        Assert.Equal(without, with);
    }

    [Theory]
    [InlineData("life 50\n", "percent")]
    [InlineData("life 250%\n", "200%")]
    public void Life_is_said_in_percent_from_0_to_200(string header, string said)
    {
        var compilation = ShosaCompilation.Compile(Samples.Solo("    arms { side:4 }", Before + header));
        var error = Assert.Single(compilation.Diagnostics);
        Assert.Equal("SH1001", error.Code);
        Assert.Contains(said, error.Message);
    }

    [Fact]
    public void A_move_said_again_is_said_a_little_differently_and_the_same_every_time()
    {
        // The same arm word on beats 1 and 5 (held to 2 and to 7): each time a little aside, by a few degrees, and the same clip twice.
        string text = Samples.Solo("    rightArm { down:1 side.up(30):1 then:1 down:1 down:1 side.up(30):1 then:2 }", Before);
        var once = Solve(text);
        var again = Solve(text);
        Vec3 OnChest(MotionClip clip, double beat)
        {
            int f = (int)Math.Round(clip.FrameAt(beat));
            return At(clip, f, Rig.RHand) - At(clip, f, Rig.RShoulder);
        }
        double degrees = Math.Acos(Math.Clamp(OnChest(once, 1.9).Normalized().Dot(OnChest(once, 6.5).Normalized()), -1, 1)) * 180 / Math.PI;
        Assert.InRange(degrees, 0.3, 12);
        Assert.Equal(OnChest(once, 1.9), OnChest(again, 1.9));
        // The elbow is kept a little bent (SoftElbow) where the word says nothing of bending.
        int f = (int)Math.Round(once.FrameAt(1.9));
        Vec3 shoulder = At(once, f, Rig.RShoulder), elbow = At(once, f, Rig.RElbow), hand = At(once, f, Rig.RHand);
        double bent = 180 - Math.Acos(Math.Clamp((shoulder - elbow).Normalized().Dot((hand - elbow).Normalized()), -1, 1)) * 180 / Math.PI;
        Assert.InRange(bent, 8, 20);
    }

}
