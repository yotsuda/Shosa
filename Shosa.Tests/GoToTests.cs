using Shosa.Core;
using Shosa.Core.Motion;

namespace Shosa.Tests;

/// <summary>`go.ROLE`: walking up to another dancer and standing face to face with it (DESIGN.md 151).</summary>
public class GoToTests
{
    private static ShosaCompilation Pair(string a, string b, string more = "") => ShosaCompilation.Compile($$"""
        tempo 120
        role a
        role b
        dancer ann humanoid on a at -1 0
        dancer ben humanoid on b at 1 0
        {{more}}
        section Main {
          a { steps { {{a}} } }
          b { steps { {{b}} } }
        }
        form { Main }
        score { dancer ann  dancer ben }
        """);

    /// <summary>The middle of the ankles on the floor, and which way the dancer faces (yaw, radians).</summary>
    private static (double X, double Z, double Yaw) Stands(ShosaCompilation compilation, string dancer, double beat)
    {
        var figure = compilation.Clip.Figures.Single(f => f.Name == dancer);
        var at = compilation.Clip.FrameAt(beat);
        int frame = (int)Math.Round((double)at);
        Vec3 left = figure.Joint(at, Rig.LAnkle), right = figure.Joint(at, Rig.RAnkle);
        double yaw = figure.Yaws.Count == 0 ? figure.Facing[0] : figure.Yaws[Math.Min(frame, figure.Yaws.Count - 1)];
        return ((left.X + right.X) / 2, (left.Z + right.Z) / 2, yaw);
    }

    private static void Faces((double X, double Z, double Yaw) who, (double X, double Z, double Yaw) other)
    {
        double toward = Math.Atan2(other.X - who.X, other.Z - who.Z);
        double off = Math.Abs(Math.IEEERemainder(who.Yaw - toward, 2 * Math.PI)) * 180 / Math.PI;
        Assert.True(off < 3, $"faces the other within 3 degrees: {off:0.0} off");
    }

    [Fact]
    public void One_walks_up_to_the_other_and_stands_face_to_face_a_handshake_apart()
    {
        var c = Pair("stand:4 | go.b:4 | then:4 |", "stand:4 | then:4 | turn.a:4 |");
        Assert.Empty(c.Diagnostics);
        var ann = Stands(c, "ann", 8);
        var ben = Stands(c, "ben", 8);
        Assert.InRange(Math.Sqrt((ann.X - ben.X) * (ann.X - ben.X) + (ann.Z - ben.Z) * (ann.Z - ben.Z)), 0.88, 0.92);
        Faces(ann, ben);
        // There on the word's beat (4), having walked in the time of the word before it: where it began at 0.
        Assert.InRange(Stands(c, "ann", 0).X, -1.02, -0.98);
        Assert.InRange(Stands(c, "ann", 4).X, ann.X - 0.02, ann.X + 0.02);
    }

    [Fact]
    public void Two_who_walk_up_to_each_other_meet_half_way()
    {
        var c = Pair("stand:4 | go.b:4 | then:4 |", "stand:4 | go.a:4 | then:4 |");
        Assert.Empty(c.Diagnostics);
        var ann = Stands(c, "ann", 8);
        var ben = Stands(c, "ben", 8);
        Assert.InRange(ann.X, -0.47, -0.43);
        Assert.InRange(ben.X, 0.43, 0.47);
        Faces(ann, ben);
        Faces(ben, ann);
    }

    [Fact]
    public void The_bracket_says_how_far_apart_and_a_handshake_after_it_is_in_reach()
    {
        var c = ShosaCompilation.Compile("""
            tempo 120
            role a
            role b
            dancer ann humanoid on a at -1.5 0
            dancer ben humanoid on b at 1.5 0
            section Main {
              a { steps { stand:4 | go.b(1.2m):4 | then:4 | }  rightArm { down:4 | down:4 | down:2 b.hand:2 | } }
              b { steps { stand:4 | then:4 | turn.a:4 | }      rightArm { down:4 | down:4 | down:2 a.hand:2 | } }
            }
            form { Main }
            score { dancer ann  dancer ben }
            """);
        Assert.Empty(c.Diagnostics);
        var ann = Stands(c, "ann", 8);
        var ben = Stands(c, "ben", 8);
        Assert.InRange(Math.Sqrt((ann.X - ben.X) * (ann.X - ben.X) + (ann.Z - ben.Z) * (ann.Z - ben.Z)), 1.18, 1.22);
    }

    [Fact]
    public void What_it_cannot_be_is_said()
    {
        // Out of range.
        Assert.Contains(Pair("stand:4 | go.b(10m):4 |", "stand:8 |").Diagnostics, d => d.Code == "SH1013");
        // A formation cannot take a role's name.
        Assert.Contains(Pair("stand:4 | go.b:4 |", "stand:8 |", "formation b { ann at 0 0  ben at 1 0 }").Diagnostics, d => d.Code == "SH1045");
        // A role danced by two dancers: which one is not written.
        var two = ShosaCompilation.Compile("""
            role a
            role b
            dancer ann humanoid on a at -1 0
            dancer ben humanoid on b at 1 0
            dancer bea humanoid on b at 1 1
            section Main { a { steps { stand:4 | go.b:4 | } } }
            form { Main }
            score { dancer ann  dancer ben  dancer bea }
            """);
        Assert.Contains(two.Diagnostics, d => d.Code == "SH1021");
    }
}
