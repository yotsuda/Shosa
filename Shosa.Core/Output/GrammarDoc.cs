using System.Text;
using Shosa.Core.Motion;
using Shosa.Core.Semantics;

namespace Shosa.Core.Output;

/// <summary>
/// The language in one file, for an AI that is about to write it: docs/GRAMMAR_FOR_LLM.md.
/// Every word list in it is printed from <see cref="Vocabulary"/>, the same table the binder
/// checks against, so the description cannot name a word the compiler does not know.
/// A test keeps the file in docs/ identical to what this prints.
/// Each rule is said once, in the section it belongs to (DESIGN.md 145).
/// </summary>
public static class GrammarDoc
{
    public static string Render()
    {
        var sb = new StringBuilder();

        void Table(string heading, Vocabulary.Word[] words)
        {
            sb.Append("| ").Append(heading).Append(" | Meaning |\n|---|---|\n");
            foreach (var word in words)
                sb.Append("| `").Append(word.Name).Append("` | ").Append(word.Doc).Append(" |\n");
            sb.Append('\n');
        }

        sb.Append("""
            # Shosa (`.shosa`) — Language Spec for LLMs

            Shosa is a text notation for human movement. You write WHAT each part of the body does and
            WHEN; the compiler decides how the body gets there (where knees and elbows go, how the weight shifts).

            This file is the whole language. A word that is not listed here does not exist: do not
            invent one. If a movement cannot be said with these words, say so instead of guessing.

            ## A complete file

            ```shosa
            // A comment runs to the end of the line.
            title "Fighter"
            tempo 120          // beats per minute, 10 to 400: here one beat is 0.5 s
            time 4/4           // beats per bar / beat unit

            role hero                      // who the choreography is written for
            dancer hero humanoid on hero     // a body that dances it

            // A pose: a named way of standing and holding the body.
            pose guard {
              steps { leftFoot.fwd(0.3m) }
              height { low(8cm) }
              arms  { fwd.up(25).bent }          // the fists up in front of the face, the elbows down
              torso { up.fwd(10).round }         // leaning 10 degrees forward, the back rounded
              head  { fwd }                      // the face level, looking ahead over the lean
            }

            // A move: a named row of words. `!hit` names a moment for the game engine.
            // The fist is out ON the beat the jab is written at, and back in guard a beat later.
            // The guard's own direction, straight: the fist goes out along one line.
            move jab { leftArm { fwd.up(25)@sharp!hit guard } }

            // A section: what each role does over a stretch of time.
            section Idle {
              hero {
                body { guard:8 }
                head { fwd.left:2 fwd:2 fwd.right:2 fwd:2 }
              }
            }

            section Punch {
              hero {
                body { guard jab:1 jab:2 | }       // in guard on beat 0; the jabs land on beats 1 and 2
              }
            }

            // A form: the sections that are played, in order.
            form Idle  { Idle }
            form Punch { Punch }

            // A score: ONE file written — who dances, and which form.
            score Idle  { dancer hero  form Idle  loop }
            score Punch { dancer hero  form Punch }
            ```

            **Nothing of this skeleton can be left out**: every file has at least one `role`, `dancer`,
            `section`, `form` and `score`. The least a file can be:

            ```shosa
            role solo
            dancer solo humanoid on solo

            section Main {
              solo {
                steps { leftFoot.fwd rightFoot.fwd leftFoot.fwd stand }
              }
            }

            form { Main }
            score { dancer solo }
            ```

            ## Document skeleton (top level)

            | Item | Meaning |
            |---|---|
            | `title "…"` | Optional. |
            | `tempo N` | Beats per minute; 90 if not written (see "A tempo: three spellings"). |
            | `time N/N` | Beats per bar / beat unit; 4/4 if not written. The time of every section that writes none. |
            | `fps N` | Frames per second of the output, and what a length in frames counts; 30 if not written. |
            | `life N%` | How much the body moves by itself and follows through (see "A body moves as a person's does"): 0% to 200%, 100% if not written. |
            | `using "parts.shosa"` | Another file joins this one (see "Files of parts"). |
            | `music "song.lys"` | The song this is danced to (see "Dancing to a song"). |
            | `role NAME` | An owner of choreography. At least one (see "Roles and dancers"). |
            | `dancer NAME humanoid on ROLE …` | A body that dances a role. At least one. |
            | `pose NAME { TRACK { target } … }` | A named pose. |
            | `move NAME { TRACK { events } … }` | A named move. |
            | `section NAME { ROLE { TRACK { … } … } … }` | A stretch of time: what each role does in it. May begin with `tempo`, `time`, `upbeat` lines (see "What a section begins with"). |
            | `form { A B A }` | The order the sections are played in. The unnamed score plays the unnamed form; `form NAME { … }` is for a score that names it. Repeat signs: "Doing it again". |
            | `score { dancer NAME … }` | One file written: who dances, and which form. At least one; `score NAME { … }` is another (see "Scores"). |
            | `formation NAME { DANCER at X Z … }` | Places for `go.NAME` in `steps` (see "Formations"). |

            Names are letters, digits and `_`. A pose or a move cannot take the name of any word of
            any table here (`low`, `side`, `stand` …: SH1005); nor can a role or a dancer (SH1003). A
            mark's name (after `!`) can be any word. Definitions can be used before or after the line
            that defines them. A role and its dancer may share a name.

            ## A tempo: three spellings

            A `tempo` can stand at the top of the file, at the start of a section, before a name in a
            form, and in a score. It is one of:

            | Written | Meaning |
            |---|---|
            | `tempo 120` | 120 beats a minute. A beat is the note of the lower number of the time in force: a crotchet in 4/4, a quaver in 6/8. |
            | `tempo 4. = 60` | 60 of that note a minute, as Lily# writes it (`4` a crotchet, `8` a quaver, `2` a minim, `.` dotted). In 6/8, `tempo 4. = 60` is `tempo 180`. Lengths are still counted in beats. |
            | `tempo 50%` | Of the tempo there would be here WITHOUT this line: in a score, the tempo it would begin at; at a section's start, the tempo in force before it; before a name in a form, that play's tempo; at the top of a file danced to a song, the song's. |

            A percentage becomes a plain tempo where it stands. At the top of a file without a song
            it is SH1038. Every tempo must come to 10–400 beats a minute (SH1001). A decimal point is
            allowed (`tempo 133.1`, `tempo 66.67%`); a fraction is not.
            Percentages in a form do not build up, since each is for one play:
            `form { Drill tempo 110% Drill tempo 120% Drill Bow }` is 100, 110, 120, then Bow at 100.
            A section that itself begins with `tempo 110%` does build up, every time it is played.

            ## Scores: what a file writes

            **One `score` is one file written, one movement from beginning to end.** It lists its
            dancers (`dancer NAME`, at least one; a dancer it does not list is not in it) and plays
            ONE form: the unnamed one, or the one it names with `form NAME`.

            ```
            form { Verse Chorus Verse }                      // the unnamed form: what the unnamed score plays
            form short { Chorus }                            // a named form, for a score that names it

            score          { dancer alice  dancer bob }      // written to dance.glb
            score practice { dancer alice  form short  tempo 80 }   // written to dance-practice.glb
            ```

            - The unnamed score is written to the input's name (`dance.glb`), `score NAME` to
              `dance-NAME.glb`. Every command writes every score; `--score NAME` writes one;
              `shosa gltf FILE --combined` puts every score into one file, an animation each.
            - Inside a score: `dancer NAME`, `form NAME`, `loop`, `inPlace`, `tempo N` (or `N%`), `title "…"`, `music "…"`.
            - A part no row writes is neutral: arms hanging, torso upright, head straight, feet side
              by side. Where a role is, which way it faces and how it is posed carry over from one
              section of the form to the next.
            - **A game character has one form and one score per movement** (`Idle`, `Walk`, `Attack` …),
              as in the complete file above.
            - `loop`: the end joins the start. The way to each row's first word is made in the loop's
              last word, so a looping walk's first step lands on beat 0 every time round, and
              `body { guard:8 }` simply stays in guard. The feet must end as they start (same stance
              and facing; travelling is fine), or SH2005.
            - `inPlace`: the steps are written the same, but the travel from start to end is taken out
              of the output and reported as a velocity, for an engine that moves the character itself.
              A patrol that comes back has velocity 0 and keeps its walk: write each way as a score of
              its own to hand both to the engine.
            - A section lasts as long as its longest track. A part no track writes at a moment (its row has
              ended, and no wider row has it) stays as it is.

            ## Tracks: one row per part of the body

            A section holds a block for each role that does something in it, and the block holds
            tracks: `section Main { solo { steps { … }  arms { … } } }`. The examples below show
            tracks alone; in a file each stands inside a role's block.


            """.ReplaceLineEndings("\n"));

        Table("Track", Vocabulary.Tracks);

        sb.Append("""
            Tracks may overlap: `body` covers everything, `arms` both arms. **Where two tracks write
            the same part at the same time, the narrower one wins**; when the narrower one has ended,
            or says `skip`, the part follows the wider one again. `body { guard:8 }` with
            `head { fwd.left:2 … }` is a guard whose head looks around; `arms { side:4 }` with
            `leftArm { up:4 }` puts the right arm to the side and the left up.

            How high the body stands is its own row, `height`: beside a wider track it changes the
            height and leaves the feet (`body { walk:4 }` with `height { low:4 }` is the walk on bent
            knees). **A step is taken or it is not**: a wider track's step (a pose's stance too) is
            taken only if that track has the feet at the step's beat. `body { wide:8 }` with
            `steps { shift.left:4 shift.right:4 }` never takes `wide`'s stance (a `shift` holds the
            feet too): write the stance as the first step of `steps`.

            ## Events: `target:length@annotation!mark`

            A track is a row of events (words): a target, then optionally `:` and a length, `@`
            annotations and one `!` mark — glued together, no spaces, **in that order** (SH1040):
            `kick:2@mirror!hit`, never `kick@mirror:2`. The target says WHERE the part arrives and in
            what shape; `@` says only HOW it gets there.

            ```
            side.up              there for one beat (the default)
            side.up:2            for two beats
            side.up:1/2          for half a beat      (also :1.5, :3/4)
            side.up:0.3s         for 0.3 seconds
            side.up:12f          for 12 frames (at the file's fps)
            side.up:2@sharp      gone to at the last moment: an accent
            fwd@sharp!hit        … and the beat it is there is named `hit`
            then:3               nothing new for three beats
            skip:3               say nothing for three beats (a wider track may)
            skip:3bar            say nothing for three whole bars (also then:3bar)
            ```

            **A word is written AT the beat the part is THERE, and its length lasts until the next
            word's beat** — like a note: a step written on beat 1 LANDS on beat 1. A word's position is
            the sum of the lengths before it. Beats count from 0 (here, on the sheet, in `shosa check`):
            a clap a dancer counts "on 3" is the word AT beat 2.

            **The way to a word is made BEFORE its beat, in the time of the word before it.** How much
            of that time:

            | Part | When it sets out |
            |---|---|
            | A step in `steps` (and `stand`, `together`) | Straight after a step it WALKS: the foot leaves soon after the other lands and swings through 80% of the word before (at most 0.6 s); the body goes on without stopping at each landing. After anything else (a `then`, a shift, a turn, a jump, the start) the foot sets out in the second half of the word before, at most 0.5 s before its beat (the body a little earlier). A walk that ends slows over its last step. A foot always STANDS on its beat. |
            | A turn or a shift in `steps` | Through ALL of the word before, as a gesture: `together:2 turn.right(90):2` turns from beat 0 to beat 2; a quick pivot is a short word. A shift does not slow at a word on its way (`shift.right:2 shift.center:2 shift.left:2` passes the middle at one speed), so it takes no `@through`. |
            | A jump, a hop, a leap | It LANDS on its beat; the bend and the flight are in the word before (in up to a second of it). |
            | Arms, legs, torso, head, hands, `height` | Through ALL of the word before: `arms { side:4 up:4 }` travels all four beats to be up on beat 4. A gesture sets out as soon as it has arrived, unless told to stay (`then`). It eases in and out, slowing at each word; `@through` passes a word without stopping (`down side:1@through up:1` is one sweep). A back-and-forth (a sway, a breath) already moves like a swing. |
            | Any word with `@sharp` | It waits, then goes in no more than 0.15 s before its beat (a step too: the stamp of a hit). |

            - **`then`: stay, then go.** `then` brings nothing new on its beat: the part stays through
              the word before it, and goes to the NEXT word through the `then`. `arms { up:2 then:2 side }`
              is up until beat 2 and moves to the side from 2 to 4; `up:8 side` drifts for eight beats,
              `up:7 then:1 side` rests and moves quickly. Of several `then` in a row only the LAST is the
              way (`up:2 then:2 then:1 side` moves in the last beat); a `then` with nothing after it
              stays. For a step and a `@sharp` word a `then` only waits (they still set out late in it);
              a shift and a turn go through all of it. A slow way across a bar line is ONE tied `then`:
              `shift.right:2 then:2~ | :2 shift.center:2` (with `then:2 | then:2` the first only stays).
            - **The first word of a row is where the part IS when the score starts**: nothing is seen
              going there. `body { guard jab }` starts in guard; the jab lands on beat 1. To show the way
              there, write first where it comes from: `arms { down side:3 }`, or `arms { then side:3 }`
              from wherever they are. There is no length 0 (SH1009), so a score cannot end on the instant
              its last word arrives: the last word arrives earlier and stays.
            - So a step on beat 0 of a score that does not loop is a foot already there (`shosa check`
              says ``solo starts with `leftFoot.fwd` already made``, for a step, a `place` or a `shift`;
              a `together` or `stand` stands as written and is not said): do not count it in how far the
              dancer goes, and give a lead-in to see it land (`steps { then:4 | leftFoot.fwd … }`).
              **A step already made is a way of standing, the weight on both feet**:
              `steps { rightFoot.fwd(0.08m).across(0.13m):4 }` stands in fifth. To begin on the foot
              stepped onto, shift to it (`rightFoot.fwd shift.right:1/4 hop:3/4`: a `leap` there does not
              know its foot, SH2012, nor a `hop` unless a leg row throws the other leg out); a `together`
              or `stand` straight after closes the left foot to the right (`shift.left` first to close
              onto the left). In a `loop` the first step is already made too, and not taken again at the end.
            - **The last word of a row stays for its length**: the score ends with the body there.
            - After a `skip` nothing had the part, so the next word sets out when the `skip` begins:
              `arms { skip:4 side }` rises through four beats, `skip:3 then side` in the last one.
            - In a later section, a row's first word is on the section's first beat and is gone to at
              the END of the section before: no earlier than that dancer's last word there (in any row),
              and no earlier than its last bar. A row may begin with `then` there too.
            - Seconds and frames are turned into beats by the tempo and mix with beats. Use them where
              no beat matters (a hit reaction).
            - `|` is a bar line. Optional, but **a bar it closes must have exactly the beats of the
              `time`** (SH1002), and in a row that has bar lines the events after the last one must fill a
              bar too (warning SH1002: pad with `skip` or `then`). Write them when you count bars; leave them out for movement not
              counted in bars (a game animation of 2.5 s).
            - **An empty bar `| |` is a bar in which the track says nothing**, so a `|` at the very start
              of a row is an empty bar: `arms { | | clap:1 then:3 | }` claps at the start of the third bar.
              `skip:10bar` and `then:2bar` count bars: for `skip` and `then` only, from the start of a
              bar, closed by the next `|` (SH1033).
            - **An event across a bar line is tied**: `~`, the line, then the rest of its length:
              `body { jab:2 kick:2~ | :1 then:3 | }` is a 3-beat kick from beat 2. It is ONE event: its
              annotations and mark go on the first part, after the `~` (`kick:2~@mirror!hit | :1`, SH1040).
              The tie needs a length before it (`kick:1~ | :3`, never `kick~ | :3`); across several lines,
              tie each (`drill:4~ | :4~ | :4 |`). Staying still needs no tie: `then:4 | then:4 |`.
            - `{ … } & { … }`: rows that happen together in one track, all starting at once; the whole
              is as long as the longest; braces on both sides. Where two rows write the same part, the
              LATER row wins: `body { { walk:4 } & { wave:4 } }` walks while one arm waves.
              **A word right before any group (`{ } q` or `{ } & { }`) has its length written**
              (`guard:1 { jab } & { stepIn }`, `stand:1 { leftFoot.fwd hop.fwd } q`): a bare word before
              `{` reads as a track's name (SH1004). A word with a dot in it needs none.
            - `!name` marks the beat its word is written at (on a move: the beat of its first word). It
              changes nothing in the movement; it is written to the output for the engine. Any event that
              moves something can carry one, and a name may be used as often as you like. `shosa check`
              lists every mark with its beat and second; the sheet writes it in green. A bar done again by
              `%` and a section played again give their marks again, each with its section and play
              (`!hit at beat 12 = 6 s   Attack, verse 2`). For a name per play:
              `verse 1 { fwd@sharp!first } verse 2 { fwd@sharp!second }`.

            ## What a section begins with

            Up to three lines can stand at the start of a section, each on its own line, before its
            first block. (Danced to a song, only `upbeat`: the tempo and time are the song's, SH1035.)

            ```
            section Waltz {
              tempo 90
              time 3/4
              upbeat 1
              solo {
                arms  { up:1 | side:3 | down:3 | }                     // begins one beat BEFORE the section: up on that beat, at the side on the section's first
                steps { leftFoot.side rightFoot.side stand | % | }          // begins at the section's first bar line
              }
            }
            ```

            - **The `time` is the section's own. A section that writes none is in the file's `time`,
              whatever is played before it.** After `form { March Waltz Coda }`, a Coda in three writes
              `time 3/4` itself (else its bars are the file's 4/4, and SH1002 says so).
            - **The `tempo` goes on**: in force from where the section is played until a section that
              writes another is played. A section that must go at one tempo wherever it is played writes it.
              The file's `tempo` is what the score begins at.
            - **One play at another tempo or time: write it in the `form`, before the name.**
              `form { March Waltz Coda tempo 132 March }`; `form { tempo 100 Drill tempo 120 Drill }`.
              It wins over what the section writes (a `tempo` alone leaves the time alone, and the other
              way round) and is **for that play only**: the next name is played as if the form wrote
              nothing (what a section writes itself still carries on to what follows it). In a repeat it
              belongs to its name on every pass. It needs a name after it (SH1037); not in a section
              (`verse 2 { tempo 132 }` is an error).
            - A bar has the beats of the section's time (bar lines, `%`, `skip:2bar` follow it). Where the
              beat's note changes between sections (4/4 to 6/8) and no `tempo` is written, the music keeps
              its speed: 120 becomes 240 (the beat is now a quaver); the other way, 6/8 at 288 into 3/4 is
              144. Where the note stays (6/8 to 9/8) only the length of the bar changes. A plain
              `tempo 100` counts the beats of the section's own time; in 6/8 `tempo 4. = 60` is easier.
              `:0.3s` and `:12f` are counted at the section's tempo.
            - A score's own `tempo N` is the tempo it BEGINS at — its first section goes at N whatever
              that section or the form writes — and later tempos keep their proportion; half speed is
              `tempo 50%`. The body answers to seconds: at another speed a jump flies longer or shorter,
              and a movement can be too fast (SH2003, naming the score) in the faster score only; a
              `@sharp` word takes its 0.15 s at any tempo.
            - `shosa check` prints, per score, its length, and per section its beats, bars, seconds,
              tempo and time:
              ```
              score: 14 beats, 8 s, 1 dancer
                March   0-8    2 bars   4 s   at 120   4/4
                Waltz   8-14   2 bars   4 s   at 90    3/4
              ```
              In 6/8, 9/8 and 12/8 also by the dotted crotchet: `at 288 (4. = 96)   6/8`. A score that
              plays one section alone does not hear what the whole piece plays before it: its form says
              the tempo (`form coda { tempo 90 Coda }`).
            - **`upbeat N`: the section's rows may begin N beats before its first bar line** (`upbeat 1`,
              `upbeat 1/2`; less than a bar, SH1036), for a word that is there BEFORE the section's first
              beat (to be there ON it needs none). A row uses it by beginning with a bar of exactly N beats
              (`arms { up:1 | side:3 | … }`); other rows begin at the bar line. It adds nothing to the
              section's length. It is done over the last N beats of what is played before, taking only
              the parts it writes (a `skip` takes nothing), at that section's tempo; the section's own
              `tempo` and `time` begin at its bar line. It can hold anything a bar can; a `%` after it
              never repeats it. At the start of a score it is not seen; in a `loop` it is done over the
              loop's last N beats.

            ## Doing it again

            Three signs, by how much is done again. (There is no `repeat`.)

            - **A few events: `{ … }` and `q`.** Each `q` after a group in braces does it again:
              `rightArm { { up.bent:1/2 side.up.bent:1/2 } q q }` waves three times. `q` is the nearest
              group before it in the same track (plain events between do not matter). Without a length it
              lasts as long as the group; `q:2` fits the group into 2 beats; `q@mirror` swaps left and right
              (`steps { { leftFoot.side stand } q@mirror }`). A `q` with no group before it is SH1026.
            - **A bar: `%`.** Alone between bar lines, `%` is the bar before it again; `%2` the two bars
              before (any number; one bar sixteen times is `a | % | %2 | %4 | %8 |`):
              `steps { vine:4 | vine:4@mirror | %2 | }`. The bars must be whole (no event tied into them,
              SH1027; ties inside a `%4` are fine) and in the same row of the same section. **To change one
              bar of a run, write that bar out instead of its `%`.**
            - **Sections: repeat signs in the `form`.** `form { |: A :| B }` plays A A B; `|: A :|*4`
              four times; `form { |: A [1. B] :| [2. C] }` plays A B A C (`[1-2. B]` is the ending of
              passes 1 and 2; every pass needs exactly one).
            - **A section played more than once that differs one time: `verse N { … }`** in the row, where
              it differs. `verse 2 { … }` is done only the second time the score plays that section;
              `verse 1,3`, `verse 1-2` likewise. What is outside a verse is done every time:
              `arms { clap:1 side:3 | % | % | verse 1 { % | } verse 2 { up:4 | } }`. Verses next to each
              other share ONE place in the row (as long as the longest), so what follows starts on the same
              beat every time; a play that no verse names says nothing there. A row only some plays have is
              all verse: `head { verse 2 { fwd.left:4 | fwd:4 | } }`. Plays are counted in the score being
              written (with a song: the times the song plays the section); going round a `loop` is not
              another play. Not in a `move` (SH1034). A verse may be whole bars (lines inside its braces) or
              part of a bar (the line after it); a `%` in it is a bar written before it in the same verse or
              before the verses.
            - A change INSIDE a longer run is written over it in a narrower track that says `skip` until
              then: `body { vine:4 | rock:4 | %2 | }` with `arms { skip:3bar | skip:2 then side | }`.

            ## Poses and moves

            ```
            pose guard { steps { leftFoot.fwd(0.3m) }  height { low(8cm) }  arms { fwd.up(25).bent } }
            move kick  { rightLeg { fwd.down.bent fwd@sharp!hit fwd.down.bent down } }   // knee up, kick, knee, down
            ```

            - **A move is written at the beat of its FIRST word**, which is gone to through the word
              before the move; each word inside is there on its own beat, counted from there. `kick` at
              beat 4 has the knee up on beat 4 and kicks on beat 5.
            - A `pose` holds, per track, ONE target and no length. A `move` holds rows of events, written
              as a section's (bar lines, `%`, `{ } q`, marks). Either may hold any track.
            - **Without a length a defined name lasts as long as it was defined** (a pose one beat, a move
              its longest track: `kick` is 4). **With a length the whole is stretched or squeezed**:
              `kick:2` kicks twice as fast. A move of Shosa's styles (`using "shosa:basics"`) written in
              half its length or less is warning SH1046: for less of it, write the row's own words. When
              counting bars, write the length.
            - **A definition does only the parts the track it is written in covers** (`leftArm { guard }`
              is the guard's left arm: how `jab` returns to guard; a track that shares no part with it is
              SH1015), **and only the parts its own rows hold**: `body { kick:4 }` leaves the arms to any
              other track, and a `rightLeg` track beside it wins over the kick.
            - `kick@mirror` swaps left and right. Only the move is mirrored, not the stance it starts from:
              free the other leg first (`steps { shift.right }`).
            - **A pose is a shape, not a movement**: a body already in it does not move. Its `steps` line
              means "standing as after this step": `guard` from neutral steps into the stance, `guard` again
              moves nothing. Stepped into, it stands on both feet; a `hop` straight after needs a `shift`
              to its foot or the other leg thrown out (SH2012).
            - **A shape held by several rows is a pose, so that its length is in one place**:
              `pose attitude { rightLeg { back.bent } arms { up.bent(30) } head { fwd.left(20) } }` and
              `body { attitude:4 then:12 }`. One part a little behind: a narrower row that holds it, then
              waits — `body { closed:1 attitude:3 }` with `arms { closed:1/2 then:1 }` brings the arms half
              a beat after the leg.
            - A pose takes `@mirror`, `@free`, `@smooth`, `@sharp`, `@linear`, `@through`; a move takes
              `@mirror` and `@free`. Definitions take no arguments: a variation is the word with the change
              written over it (a narrower track, a later `&` row). A move may hold a `body` row of other
              moves: `move pass { body { vine:4 vine:4@mirror } }`.

            ## Files of parts: `using`

            ```shosa
            // hero.parts.shosa: poses and moves only. It needs no role, section, form or score.
            pose guard { steps { leftFoot.fwd(0.3m) }  height { low(8cm) }  arms { fwd.up(25).bent } }
            move jab   { leftArm { fwd.up(25)@sharp!hit guard } }
            ```

            ```shosa
            // combo.shosa
            using "hero.parts.shosa"

            role hero
            dancer hero humanoid on hero
            section Combo { hero { body { guard jab:1 jab:2 | } } }
            form { Combo }
            score { dancer hero }
            ```

            - `using "FILE"` is a top-level line, a path from this file's folder. **The file joins this
              one**: everything it writes is as if written here, after this file's own lines. It may have
              `using` lines of its own (paths from ITS folder). Each file comes in once; a loop of files is
              no error.
            - **A name is defined once in all of them** (SH1005): write a variation under a name of its own.
            - A file of parts (poses, moves, `using`; no role, dancer, section, form or score) is no error
              and writes nothing. `shosa check` on it lists what it offers
              (`a file of parts, for using: pose guard, move jab (2 beats)`).
            - What is wrong in a file brought in is said on its `using` line, with the file and line
              (`In hero.parts.shosa, line 3: …`). A file that is not there is SH1039.
            - A move counts bars in the time, and seconds in the tempo, of the file that uses it.
            - **Shosa has files of parts of its own**, a style's poses and moves each: `using "shosa:basics"`,
              `"shosa:idol"`, `"shosa:pop"`, `"shosa:jazz"` (experimental: `"shosa:ballet"`, `"shosa:break"`),
              from any folder. What each holds is in the choreography guide (`shosa guide`; in the editor,
              the tool `shosa_guide`).

            ## Gesture targets (arms, legs, torso, head)

            A target is a direction, written as words joined by dots, then, for a part that takes one,
            the shape it arrives in (see "Shapes"). (`shoulders` and `hips` have words of their own.)


            """.ReplaceLineEndings("\n"));

        Table("Direction", Vocabulary.Directions);
        Table("Up and down", Vocabulary.Poles);

        sb.Append("""
            - One word is one of the four ways, level: `fwd`, `side`, `back`.
            - **A number in brackets belongs to the word before it: how far toward that word.** Two
              directions make a diagonal, 45° between them (`fwd.side`); with degrees on the second, that
              far from the first toward it, 0 to 90: `head { fwd.left(30) }`, `rightArm { fwd.across(18) }`
              (with square shoulders the fist ends in front of the middle of the body; turned shoulders need
              a smaller number, about 5 side-on: read the fist in `shosa clip`). `fwd.left(90)` is `left`.
            - **Up or down comes last, with the degrees above or below level**: `fwd.up(30)`,
              `fwd.left(30).up(10)`. Without brackets 45. An arm swinging in a walk is `fwd.down(70)` /
              `back.down(70)`.
            - `up` or `down` alone is straight up or down. **Written first, they are measured from upright
              (or from straight down)**: `up.fwd(10)` is 10° forward of upright. A torso's lean is said so:
              `torso { up.fwd(30) }` bows 30°, `up.back(20)` leans back, `torso { fwd }` is folded level.
              After `up.` or `down.` comes one way only.
            - Brackets need two directions square to each other and stand on the second: `left(30)`,
              `fwd.back(30)`, `fwd(30).left` and `fwd.30` are errors (SH1013). `@mirror` swaps the sides.
            - `low`, `mid` and `high` are heights, not directions (see "Height").
            - **Arms and legs say `side` / `across`, never `left` / `right`** (SH1011): so `arms { side }`
              is right for both arms. The torso and the head say `left` / `right`, never `side` / `across`.
            - For an arm the direction is where the HAND is from the shoulder; for a leg, the foot from the
              hip; for the torso, where the spine points (`up` upright); for the head, where the face looks.
            - **Every direction is measured from the way the feet face, level with the floor** — arms,
              legs, torso and head alike. `down` is toward the floor even when the torso leans, and
              `head { fwd }` looks straight ahead over a bow (in line with a 30° bow: `fwd.down(30)`, or
              `head { fwd.body }`). The head's left and right do not follow the shoulders or the hips.
              **What nobody writes is not measured**: unwritten arms hang, an unwritten head looks along
              the chest (so it bows with a bow).
            - **A body is never quite still**: in rows nobody writes (`torso`, `head`, `hips`, and `steps`
              while both feet stand) it breathes, its weight drifts a few centimetres, and the chest and
              head go a little with the arms. Unwritten arms swing while the feet walk, unwritten hips and
              shoulders turn a few degrees with the legs: do not write the swing of a plain walk. A written
              `torso` and `head` still breathe and drift, less (about half), on top of their words.
            - **A body moves as a person's does** (`life`): before a big movement a part winds up a little
              the other way, it goes a few centimetres past where it stops and settles back, the elbow leads
              the hand, the chest goes a little after the hips (a step aside leaves it behind for a moment).
              A word said again is said a few degrees differently, and an arm sent in a direction keeps its
              elbow a little bent (`bent(0)` straightens it). A slow movement has almost none of this; a
              `@sharp` one the most. A hand held at a place (`chest`, `clap`, `hip`, another's hand, the mic,
              the thigh sitting) stays exactly there. It is the same for the same text, and a loop still
              joins. `life 50%` is half of all of it, `life 0%` none: the body moves exactly as written.
            - **An arm at `down` hangs as an unwritten arm does** (the elbow a little bent, the hand by the
              thigh): `down` puts an arm back.
            - **A part follows the torso only when its target says `.body`**: arms at `up` stay vertical
              while the torso leans to the side. With the lean, write the arms with `.body` over the same
              beats: `torso { left.up:2 up:2 }` with `arms { up.body:2 up:2 }`.
            - `bent` brings the hand or foot closer along the same direction (a right angle; `bent(40)`, see
              "Shapes"). A raised knee is `fwd.bent` or `fwd.down.bent`; a guard is `fwd.up(25).bent`.
              **A hand travels straight from where it is to the target**: from that guard, `fwd.up(25)@sharp`
              punches along one line (to `fwd` it would chop down). Both hands at a place near the middle
              (`chin`, `chest`) cross the elbows: for two arms side by side use a direction.
            - **Never send a part straight to its exact opposite** (`down` to `up`, `fwd` to `back`): the
              way round is unwritten (warning SH2001). Go through a target between: `arms { fwd up }`.
            - **A leg swings about the hip**: from behind to the front it passes under the hip, through
              `down`. An arm goes the shortest way round (`back.up(20)` to `fwd` goes over the top).
            - **An arm never goes through the head**: a direction whose arm would pass within 15 cm of the
              head's middle (`up.across(25)`, overhead and in across the middle) is turned forward about the
              shoulder just enough to pass in front of the head.

            An arm can go to a place on its own body instead of a direction:


            """.ReplaceLineEndings("\n"));

        Table("Arm target", Vocabulary.Anchors);

        sb.Append("""
            `arms { clap!clap }` claps on its beat (`@sharp` for a crisp one); `arms { shoulder.across }`
            folds the arms. `thigh` and `knee` are on the leg of the hand's own side, wherever it is;
            standing upright the knee is out of reach (an arm reaches 0.6 m): bend for it
            (`torso { up.fwd(40) }`, `height { low(20cm) }`). SH2006 does not check your own body: read
            the hand in `shosa clip`.

            **`stay`: the hand stays where it is in the room** (on a counter, a rail) while the body moves;
            the elbow follows. **It is timed as `then`**: it holds through the word BEFORE it, and its own
            length is the way to the next word. `rightArm { fwd.down(40).bent(30):4 stay:1 down }` with
            `torso { up:2 up.fwd(30):2 up }` keeps the hand still through beats 0–4 while the torso bows,
            and lowers it in beat 4–5. In a loop a last `stay` is the way back to the first word: give the
            length to the word before (`arms { counter:15/4 stay:1/4 }`). A body that goes farther from the
            hand than the arm reaches is SH2015. Arms only.

            An arm or the head can take a place on ANOTHER dancer, by its role: `ROLE.PLACE`.
            `rightArm { b.hand:2 }` reaches for b's right hand, `head { b.head }` looks at b.


            """.ReplaceLineEndings("\n"));

        Table("Place", Vocabulary.Parts);

        sb.Append("""
            - The role must be danced by exactly one dancer (SH1021). An arm reaches about 0.6 m from the
              shoulder: bring the bodies within reach with their `at` (the middle of the feet) and steps.
              Short of it is SH2006, which says how far. Hands that meet in front: about 1 m apart; above
              the heads or beside the hips (`.high`, `.low`): about 0.8 m; same-side hands `.low`: about
              0.7 m; low with deeply bent knees: 0.8 m, leaning in a little (`torso { up.fwd(20) }`).
            - Two bodies are in the same place (SH2007) when their trunks come within about 0.2 m, or their
              standing legs go through each other (a leg in the air is not checked).
            - Both reaching hands that say the same level meet there: `a { rightArm { b.hand.high } }` with
              `b { rightArm { a.hand.high } }` is a high five; `.mid` meets at shoulder height, `.low` beside the hips.
            - **A handshake** (`b.hand` with `a.hand`, no height) meets palm to palm, the two hands side by side:
              each wrist a little back toward its own body and to its own side.
            - **Hand in hand.** `hand` is the hand of the SAME side (a handshake). Side by side, name the
              inner hand: `a { leftArm { b.rightHand.low:2 then:6 } }` with
              `b { rightArm { a.leftHand.low:2 then:6 } }` meet on beat 2 and stay joined through the `then`,
              while the two walk, sway or bow (a hand that holds another follows it until the row's next
              word takes the arm away). Two who face take both hands: `leftArm { b.rightHand }` and
              `rightArm { b.leftHand }` each. Under `@mirror` and for a mirrored dancer the hand named swaps
              with the arm.
            - **`neighbor`**: in an arm's row, in place of a role, the nearest dancer on THAT ARM'S side when
              the word arrives, of any role (within 2.5 m; beside counts more than before or behind). So one
              role danced by a whole line says it once:
              `line { arms { neighbor.hand:2 then:2 neighbor.hand.high:2 then:2 down:2 } }`.


            """.ReplaceLineEndings("\n"));

        Table("Place", Vocabulary.NeighborParts);

        sb.Append("""
            - Unwritten, a neighbour's hands meet `.low`. `neighbor.hand` and the role's hand (`a.leftHand`)
              name the same hand, whichever the other dancer writes.
            - **With nobody on that side (the ends of a line)** the arm hangs as an unwritten arm (with
              `.high` it goes up, open). Nothing is said. `leftArm { neighbor.hand }` for one side only.
            - The neighbour is found when the word arrives and kept while it holds: walk to the formation
              first (`go.line`), then take hands.
            - Hand in hand, two stand 0.6 to 1.1 m apart; farther is SH2006.
            - **A held hand turns to the other by itself**: lifted hands (`.mid`, `.high`) palm to palm;
              hands beside the hips stay as the arm has them. A `hands` row that says the palm wins.

            ### Legs

            `leftLeg` / `rightLeg` are for a leg that carries NO weight: make the gesture, then put the leg
            back with `down`.

            - From both feet the weight goes over the other foot by itself as the leg lifts, and comes back
              as it is put down. After a step the weight is on the foot that stepped, so the OTHER leg is free.
            - After a `hop` or a `leap` the foot that did not land is held low behind, off the floor: a leg
              row may shape it (`rightLeg { back.up(10) }`: a landing in arabesque), and its `down`, or the
              next word of `steps` that moves it, puts it on the floor. While a leg's row holds it up, a
              step does not (SH2013): the row says `down` first.
            - A leg gesture while either foot is in the middle of a step, or with the other leg also off the
              floor, is SH2004 — except in the air of a jump, a hop or a leap, where both legs may take a
              shape (a split leap: `leftLeg { fwd }` with `rightLeg { back }`). The leg lifts through the
              word BEFORE its gesture, so keep steps out of that word: `rightLeg { skip:3 then fwd.bent down }`.
            - `down` puts the foot where it stood before the gesture; after a hop or a leap, beside the
              standing foot at standing width, the weight staying on the standing foot.
            - **`skip` in a leg's row lets the leg go back to `steps`** over the time of the `skip`
              (`rightLeg { side:4 skip:4 }` holds the leg out for four beats and lets it go in the next
              four): it goes where the steps have it, and a step of that foot in that time carries it there
              straight from the air (a foot closing from the ankle into fifth:
              `leftLeg { otherAnkle.back:4 skip:1 }` with `steps { … leftFoot.fwd(0.08m).across(0.13m) }`).
              With no step it goes back to where it stood (after a hop it stays up until a step or `down`).
              To keep a leg as it is, write `then`.
            - **A foot along the floor: the direction closed by `floor`**: `rightLeg { side.floor }` (also
              `fwd.floor`, `back.floor`, `fwd.side(30).floor`) is the leg straight, the foot pointed, the toe
              on the floor as far out as the leg reaches (a tendu). The toe slides out and back: a dégagé is
              `side.floor:1/2 side.down(70):1/2 side.floor:1/2 down:1/2`, a rond de jambe
              `fwd.floor side.floor back.floor down`. **With `bent` the toe stays on the floor, nearer, the
              heel up**: `back.floor.bent(40)` rests the foot on its toe behind, `fwd.floor.bent(30)` taps it
              in front. A foot going between the floor and the standing foot goes round the standing ankle.

            A leg in the air can also send its toe to a place on the other leg:


            """.ReplaceLineEndings("\n"));

        Table("Leg target", Vocabulary.LegAnchors);

        sb.Append("""
            `rightLeg { otherKnee:2 down }` is a retiré (passé); `rightLeg { otherKnee fwd.up(15):2 down }` a
            développé through it. The bend follows from the place (no `bent`); the knee points where the
            foot does (forward with the legs parallel, to the side turned out) or as `knee(…)` says
            (`otherKnee.knee(fwd)`). The place is found wherever the other leg is. `otherShin` and
            `otherThigh` are half-way along the shin and the thigh (their fronts; `.back` their backs).

            **The foot of a leg in the air: `pointed`, `flexed`.** A lifted foot lies level unless its word
            says: `fwd.down(45).pointed` stretches it along the shin (a battement, `back.up(10).pointed` in an
            arabesque), `fwd.flexed` pulls the toes toward the shin. They are shape words (after `bent` and
            `knee(…)`). A toe sent to the floor or to the other leg is pointed already and takes neither; in
            the air of a jump every foot points by itself.

            ### Shapes: `bent`, `elbow`, `knee`, `pointed`, `flexed`, `round`, `tilt`, `body`

            After the direction a target may say the shape the part arrives in, with words joined on by
            dots, **each once and in this order** (SH1012 otherwise):


            """.ReplaceLineEndings("\n"));

        Table("Shape", Vocabulary.Shapes);

        sb.Append("""
            ```shosa
            arms     { fwd.across(30).down(70).bent(40).elbow(side) }   // ballet's low rounded arms (bras bas): the hands 19 cm apart in front of the hips
            arms     { fwd.across(15).down(25).bent(50).elbow(side) }   // rounded in front of the body (first): the hands 12 cm apart, at the diaphragm
            arms     { fwd.up(70).bent(40).elbow(side) }                // overhead (fifth, en haut)
            arms     { side.fwd(20).down(15).bent(20) }                 // open to the sides (second)
            arms     { fwd.down(15).bent(40).elbow(side) }              // NOT rounded: the hands go forward, a shoulder's width apart
            rightLeg { back.bent.knee(side.up) }             // an attitude: the thigh 30° above level, the knee out and above the foot
            torso    { up.fwd(10).round }                    // a boxer's hunch
            ```

            - **`bent` is a right angle; `bent(N)` bends the elbow or knee N degrees**, from 0 (straight) to
              150. The hand or foot stays in the written direction and comes closer. **A leg's direction is
              the FOOT's from the hip, not the thigh's**: bending lifts the knee above that line. Turned out
              with `knee(side.up)`: `back.bent` has the thigh 30° above level and the foot at hip height,
              `back.down(35).bent` the thigh level. To give a thigh's angle, write it and read the hip and the
              knee in `shosa clip`.
            - **Rounded arms bring the HANDS to the middle with `across`** (15 to 30, as above): `fwd` keeps
              them a shoulder's width apart however the elbows are held. Past about `across(30)` with a deeper
              bend the hands cross: read the gap in `shosa clip`.
            - **`elbow(DIRECTION)` / `knee(DIRECTION)`: which way the joint points**, written as an arm's or a
              leg's direction (`side` is the limb's own side). Without it an elbow hangs down, back and a
              little out, and a knee points where its foot does. Only the part square to the limb counts:
              pointed along the limb it says nothing (SH2011). On a straight arm `elbow` turns the arm about
              its length (`side.elbow(back)` turns the palm forward).
            - **`round`: the back is rounded.** Without it the torso leans with a straight back, folding at
              the hips. `up.fwd(10).round` is a hunch, `up.round` a slouch; the chest leans about 15° further
              than the word says. It always rounds forward: there is no word for arching back.
            - **`tilt(SIDE(N))`: the head tilted**, an ear toward its shoulder, up to 45:
              `head { fwd.tilt(left(15)) }`. It is the line of the eyes from level in the room, and does not
              change where the face looks. Without it the head sits square on the neck and tips with a side
              bend; `tilt(left(0))` keeps the eyes level over it.
            - **`body`: measured from the chest**, not the room, so the part leans with the torso (an arm, a
              leg, the head; `elbow(…)` too).

            ### Turnout: `turnout`

            **`turnout` says how far each foot, and its knee, points out from the way the body faces**, in
            degrees seen from above (a ballet dancer stands turned out).


            """.ReplaceLineEndings("\n"));

        Table("Turnout", Vocabulary.TurnoutWords);

        sb.Append("""
            ```shosa
            turnout { out(80) }                 // a dancer's turnout from the first beat: each foot 80° out
            turnout { parallel:4 out(45):4 }       // parallel, turned out 45° by beat 4
            ```

            - The number is each leg's own and always written: `out(90)` puts the two feet in one line. Both
              legs turn alike, also under `@mirror`.
            - **The knees bend the way the feet point**: turned out, a plié takes the knees over the toes,
              and a raised knee points to the side. The hips, the torso and where the steps go do not change.
            - **`together` closes the feet touching; turned out, the heels touch** (at `out(90)` heel to heel
              in one line; parallel, side by side). The turnout at the beat `together` lands counts, so write it
              first. `stand` closes to standing width however the legs are turned.
            - It moves as a gesture does, and is kept until a word changes it, across sections too. A row
              nobody wrote is `parallel`. A pose may hold it, and a pose's name in the row is its turnout.

            ## Off the feet: `hands`, `head`, `back`, `seat`, `knees` … `feet`

            The `steps` row says where the weight is, and it need not be on the feet: a word puts it on
            another part of the body on the floor, and `feet` stands up again.


            """.ReplaceLineEndings("\n"));

        Table("Carries the weight", Vocabulary.Bases);

        sb.Append("""
            ```shosa
            // A handstand: fold, the hands down 0.6 m ahead, the body over them; and down again where it stood.
            steps { stand:2 then:2 | hands.fwd(0.6m):4 | then:2 feet.back(0.6m):2 | }
            torso { up:2 fwd.down(30):2 | down:4 | then:2 fwd.down(30):1 up:1 | }

            // Sitting on the floor, the knees up and the hands behind; then lying back.
            steps { stand:2 seat.back(0.3m):2 | then:4 | }
            torso { up:4 | up:2 back:2 | }
            legs  { down:4 | fwd.floor.bent(90):4 | }
            arms  { down:4 | back.floor:2 down:2 | }

            // A headstand that spins once, the legs in a V, the hands on the floor beside the head.
            steps { stand:2 head.fwd(0.4m):2 | then:2 turn.left(360):2 | }
            torso { up:1 fwd.down(40):1 down:2 | then:4 | }
            arms  { down:2 side.floor:2 | then:4 | }
            legs  { down:4 | side.up(40):4 | }
            ```

            - **Timed as a `shift`: the body goes there through ALL of the word before.** Give it time: a
              second down to the floor or up from it reads as a person.
            - **Where it is put is measured from where the weight was**: `hands.fwd(0.6m)` puts the hands
              0.6 m ahead of the middle of the feet, `seat.back(0.3m)` sits 0.3 m behind, `feet.back(0.6m)`
              stands up 0.6 m behind the hands (`left`, `right` too; none: on the spot). The feet come back at
              standing width, facing as the body does.
            - **On `hands`, `head`, `back`, `front` the whole body is tipped as the `torso` row says**, in the
              room: `down` is upside down (a handstand), `fwd.up(15)` a plank (on `hands`), `back` flat on the
              back, `back.down(25)` rolled onto the shoulders, `fwd` flat on the front. An unwritten torso is
              `up` (on `hands`: sitting between the arms). The chest faces as the shortest tip from upright
              leaves it; `facing(…)` after the direction says it: `down.facing(fwd)` (a cartwheel's upside-down:
              `up left:1@through down.facing(fwd):1@through right:1@through up:1`), `back.facing(down)`. Never
              straight from `up` to `down` (SH2001). **The head of a tipped body is measured from its chest**
              (`head { fwd }` square on the body, `fwd.down(30)` chin to chest).
            - **`seat` and `knees` (and `leftKnee`, `rightKnee`) stand on level hips**, as the feet do: the
              torso leans from them (`torso { back }` lies down from sitting), `shoulders` and `hips` turn them.
              On the knees `height` sits the hips back toward the heels (`low(30cm)`; `mid` kneels up).
            - **The legs are free, and their rows point them in the room** (`legs` both, mirrored): upside down,
              `legs { side.up(40) }` is a straddle. An unwritten leg, or one sent `down`, lies along the trunk
              (out in front of a seat). `DIR.floor` puts a toe on the floor (`legs { back.floor }` under a plank,
              `fwd.floor.bent(90)` knees up before a seat); `.body` measures from the trunk
              (`legs { fwd.bent(120).body }`: tucked). Kneeling, a leg is the floor's.
            - **A hand that carries the weight is on the floor at its place**, both a shoulder's width apart;
              its arm's row says only how far the elbow bends (`arms { down.bent(90) }`: a push-up's low point)
              and where it points. `leftHand` / `rightHand` carry on one hand, the other arm free. Any other arm
              is its row's: `DIR.floor` puts a hand on the floor that way (`arms { side.floor }` beside a
              headstand, `back.floor` behind a seat; standing too, when low enough), and an unwritten arm lies
              along the body.
            - **`turn.left(720)` turns the body on what carries it** (a headspin, a backspin, a turn on the
              hands). No other word of `steps` works off the feet: a step, a jump, a shift, `stand` need the
              feet (SH2025: write `feet` first).
            - On the way from one to another the old support holds until the body has set off, and the new one
              is there before it arrives: fold first (`torso { fwd.down(30) }` in the word before `hands`).
            - The floor stops a hand and a foot; elbows and knees are not kept out of the floor or the body:
              read the sheet.
            - Not said (yet): weight shared by a number between two parts; walking on the hands (put them again,
              both at once); a roll that travels; lifting or leaning on another dancer.

            ## The hands: `hands`, `leftHand`, `rightHand`

            An arm's row says where the wrist is; the hand's row says **the shape of the fingers, then which
            way the fingers point and the palm faces.** `hands` writes both (mirrored); `leftHand` /
            `rightHand` one.

            ```shosa
            hands     { fist }                                // both fists, from the first beat
            rightHand { relaxed:3 then:1 point:4 }            // hanging, then pointing by beat 4
            hands     { spread.fingers(up).palm(fwd) }        // jazz hands: the fingers up, the palms to the front
            rightHand { open.palm(up):2 fist.palm(up):2 }     // a hand held out, closing
            hands     { fist.index(0).middle(0) }             // a finger of its own after the shape: 0 straight, 90 closed
            ```


            """.ReplaceLineEndings("\n"));

        Table("Hand shape", Vocabulary.HandShapes);
        Table("Finger", Vocabulary.Fingers);
        Table("The wrist", Vocabulary.HandTurns);

        sb.Append("""
            - **A word is the whole hand, in this order**: one shape; any finger of its own (`thumb`, `index`,
              `middle`, `ring`, `little`, closed 0 to 90); `fingers(…)`; `palm(…)`. What it does not say is the
              relaxed hand, turned as the arm has it: `fist` after `open.palm(up)` lets the palm go. Write the
              palm again to keep it: `open.palm(up) fist.palm(up)`.
            - **`fingers(…)` and `palm(…)` take an arm's direction**, in the room; `side` is the hand's own side
              (`hands { open.palm(across) }`: palms toward each other). The fingers go on along the forearm
              unless `fingers(…)` bends the wrist, at most 80° from the forearm: `arms { fwd }` with
              `hands { open.fingers(up).palm(fwd) }` is a stop sign; with the arm hanging, `fingers(up)` cannot
              be. Only the part of `palm(…)` square to the fingers counts (`fingers(up).palm(up)` says nothing
              of the palm, SH2011). Without `palm(…)` the palm lies as the arm has it: toward the thigh with the
              arm hanging, forward and a little out with the arm raised overhead (the upper arm turned out, as a
              person raises it).
            - **It moves as a gesture does**: `hands { open:4 fist }` closes slowly over four beats; `fist@sharp`
              or `open:3 then:1 fist` snaps shut. It is kept until a word changes it, across sections too. A row
              nobody wrote is `relaxed`.
            - The hand's words are not reserved: a file may name a move `point`. A pose or a move may hold the
              hands (`pose guard { arms { fwd.up(25).bent }  hands { fist } }`).
            - Two hands make one shape (a heart) by where the arms put them: read the wrists in `shosa clip`.
              `shosa check --at` reads a hand back.
            - The figure of sticks has no fingers; a character (`dancer … "girl.vrm"`) shows them, and an
              export of a dance with a hand's row has the hand bones (VRM's names). A hand that holds a mic or
              juggles is the mic's or the juggling's while it does.

            ## The face: `face`

            A character (`dancer … "girl.vrm"`) has a face. Its row says **a look, then the eyes** (either alone too):

            ```shosa
            face { smile(50) }                                  // a smile held through the whole dance
            face { smile(50):3 smile(60).winkRight:1 | surprised:2 smile:2 | }             // a wink on beat 3: the eye opens again by itself
            face { neutral:4 | relaxed.closed:4 | sad(40):4 }   // at rest, eyes shut in a soft smile, a little sad
            ```


            """.ReplaceLineEndings("\n"));

        Table("Look", Vocabulary.FaceLooks);
        Table("Eyes", Vocabulary.FaceEyes);

        sb.Append("""
            - **A word is the whole face**: one look (or none: at rest), then the eyes. A bracket is how much,
              in percent: `smile(50)`, `closed(50)`.
            - **Two kinds of eye word.** `closed`, `closedLeft`, `closedRight` shut the eyes and they STAY shut
              until a word opens them (`open`, or any word that says no eyes). `winkLeft`, `winkRight`, `blink`
              are the whole gesture: shut on the beat, open again by themselves, whatever comes after.
            - `smile` alone is the character's whole happy face, which often narrows the eyes: **a smile to
              dance in is `smile(40)` to `smile(60)`**; the full `smile` for an accent.
            - **It is there on its beat and changes in a moment**: a look takes the last 0.2 s before its beat,
              an eye 0.08 s. A wink on beat 3 is `smile(50):3 smile(50).winkRight:1` (the look written again:
              the word is the whole face). A look is kept until a word changes it, across sections too. No `@`
              but `@mirror` (the other eye).
            - **The eyes blink by themselves**, with a `face` row or without; not while the row has an eye shut.
              The mouth of a dancer who sings goes on singing under any look.
            - The face's words are not reserved. A pose or a move may hold a face. **A `face` row beside `body`
              wins over the face a pose brings**: leave the pose its face with `skip`, then write the look again
              (a pose's look stays): `body { bounce:4 | then:2 peaceEye:2 | bounce:4 | }  face { smile(50):4 | skip:4 | smile(50):4 | }`.
            - The preview shows it on a character; a `.vrma` keys VRM's expressions. `.glb` and `.bvh` have no face.

            ## The shoulders and the hips: `shoulders`, `hips`

            The torso says where the spine points (its lean). **`hips` says where the line of the hips points,
            `shoulders` where the line of the shoulders points, each in degrees from the way the feet face**,
            seen from above, over feet that stay where they stand.


            """.ReplaceLineEndings("\n"));

        Table("Shoulders", Vocabulary.ShouldersWords);
        Table("Hips", Vocabulary.HipsWords);

        sb.Append("""
            ```shosa
            shoulders { center:2 left(30):2 center:2 right(20):2 }   // square, 30° left on beat 2, square on 4, 20° right on 6
            hips      { center:4 left(15):4 }                     // the hips 15° left on beat 4: under square shoulders
            ```

            - `left` is the way `turn.left` goes: the RIGHT shoulder (hip) comes forward. A right-handed
              punch that lands is `left`.
            - The number is always written (`left(30)`, `left(7.5)`). The hips turn up to 45, the shoulders up
              to 90; more is SH1013 (to face another way, turn the feet).
            - **Each row is from the feet, not one on the other**: `hips { left(20) }` with `shoulders { left(45) }`
              is hips 20°, shoulders 45°. `hips { left(30) }` alone turns the hips under square shoulders; to take
              the shoulders round too, write both.
            - **The chest turns at most 60° on the hips**: `shoulders { right(90) }` over square hips gets to 60°
              (SH2010, saying how far); over `hips { right(30) }` it is side-on.
            - Under a lean the number is still seen from above, so the chest may have to turn further: bent
              60° forward over square hips the shoulders get to about 41° (SH2010 says what to change).
              **Bent level (`torso { fwd }`) a turn does not show from above at all**: point the bend that way
              instead (`torso { fwd.right(60) }` with `shoulders { right(60) }`).
            - The arms hang on the shoulders and go round with them, but **an arm's direction is still measured
              in the room**; one that says `.body` goes round with the chest. A hand on the `hip` or `belly` goes
              with the hips. The feet, the legs and **the head do not turn**: the face looks where the `head`
              row says (to look over the shoulder, turn the head too: `head { fwd.left(60) }`).
            - **A head turns on the chest no further than a neck does**: as written up to 40°, then less and
              less, never past about 55°. Sent further (`head { left }` over square shoulders, `ROLE.head` of
              a dancer beside), the face stops short and a character's eyes look the rest of the way. To face
              further round, turn the shoulders too: `shoulders { left(40) }` with `head { left }`.
            - They move as a gesture does (`@sharp` for the snap of a punch). A row nobody wrote is `center`. A
              turn is kept until a word changes it, across sections too.
            - In a pose it is the stance's own; a move that turns comes back with the pose's name in the same row
              (`guard@mirror` there is the mirrored stance's turn). The pose needs a row of that name (SH1015):

            ```shosa
            pose guard { arms { fwd.up(25).bent }  torso { up.fwd(10).round }  hips { right(10) }  shoulders { right(20) }  head { fwd } }
            move cross {
              rightArm  { fwd.down.bent fwd.up(25)@sharp!hit guard }   // elbow back, fist out, back to guard
              hips      { right(20)     left(15)@sharp       guard }   // the hip back, and through
              shoulders { right(40)     left(35)@sharp       guard }   // the shoulder back, round with the fist, back
            }
            ```

            - Two rows of an `&` that turn the shoulders (or the hips) at the same time: the later row has them
              and the earlier is warned (SH2009). A row that only stands in a pose's turn loses nothing and is
              not warned; a `skip` leaves them to the other row.

            ## The feet: `steps`

            The `steps` track says where the weight is.

            **A step** — `FOOT.DIRECTION`: `leftFoot.fwd`, `rightFoot.side`, `leftFoot.back`. The foot LANDS on
            the word's beat and carries the weight from then on. How far is a bracket in metres:
            `leftFoot.fwd(0.3m)`, `leftFoot.side(0.4m)`.


            """.ReplaceLineEndings("\n"));

        Table("Foot", Vocabulary.Feet);
        Table("Step direction", Vocabulary.StepDirections);

        sb.Append($$"""
            - A foot is `leftFoot` / `rightFoot`; `left` and `right` are always the dancer's own left and right
              (`jump.left`, `turn.left(90)`, `shift.left`).
            - **A step is placed from the OTHER foot, not from where the stepping foot was.** `leftFoot.fwd` puts
              the left foot one stride ({{Rig.Stride}} m) ahead of the right one, so `leftFoot.fwd rightFoot.fwd`
              walks, and `leftFoot.fwd rightFoot.side` puts the right foot level with the left and apart from it.
              So a foot already ahead does not advance by stepping "ahead" again: to move a stance forward, reach
              with the front foot and close with the back one (`leftFoot.fwd rightFoot.back(0.3m)`).
            - `side` is {{(Rig.Stance + Rig.SideStep).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}} m apart (`side(0.4m)`: the feet 0.4 m apart); standing width is {{Rig.Stance}} m.
              Directions combine (`leftFoot.fwd.side`). A step with `side` in it carries the body {{Rig.SideStep}} m
              that way once the other foot has followed. `back` is the same {{Rig.Stride}} m as `fwd`:
              `leftFoot.fwd stand rightFoot.back stand` goes out and comes home.
            - `across` crosses the foot over the other's line, 0.08 m past it and 0.12 m in front; `back.across`
              just behind (a grapevine's cross-behind). Each word measures its own way: `across(0.13m)` is how far
              the feet cross, `fwd` / `back` how far in front or behind: `fwd(0.08m).across(0.13m)` is a fifth
              position. Since the next step is placed from the crossed foot, side / cross / side drifts by that
              0.12 m: alternate front and behind, or give the next side step the way back (`rightFoot.side.fwd(0.12m)`).
            - `@turn(SIDE(DEGREES))` turns DURING the step: `leftFoot.fwd@turn(left(90))`; `leftFoot.place@turn(left(45))`
              swivels on the standing foot, so turning on the spot wanders a little (half round in two of 90° ends
              {{Rig.Stance}} m back; a whole turn ends where it began).
            - **A walk along a curve is steps that each turn a little**:
              `steps { stand:2 { leftFoot.fwd@turn(left(15)) rightFoot.fwd@turn(left(15)) } q q q q stand:2 }`
              is ten steps round 150° of an arc. The radius is the stride over one step's turn in radians (0.5 m
              steps of 15°: 1.9 m; of 30°: about 1 m). `check` says where the dancer ends and how far it has turned:
              count to a place with that.
            - A step says nothing of how high the body stands (`height`, kept until changed). The same foot twice
              in a row is allowed.

            **Other things the feet do:**


            """.ReplaceLineEndings("\n"));

        Table("Event", Vocabulary.SupportActions);

        sb.Append("""
            - `together` and `stand` move the foot that does not carry the weight: `together` closes it touching
              (turned out, heel to heel), `stand` to standing width. Where the weight is on both feet (after
              `jump.apart`, `shift.center`, a first step already made) the weight goes first to the foot it is
              nearer (the RIGHT one when between), and the other foot closes to it: `jump.apart:1 shift.left:1 stand:2`
              closes onto the left. A wide stance slides the foot in along the floor. `jump.stand` jumps them in
              to the middle. To STAND with the feet apart from the start, begin `steps` with `leftFoot.side` (or
              `jump.apart`).
            - `shift.left`, `shift.right`, `shift.center`: the weight moves over that foot (or between them); no
              foot leaves the floor. **The hips sink no more than 3 cm for it**, so in a wide stance they go only
              part of the way (0.5 m apart: half way to the foot). To go over the foot in a wide stance, write the
              lunge's depth in `height`: `steps { leftFoot.side(0.7m) shift.right:1 }` with
              `height { mid low(15cm):1 }` is a side lunge over the right foot.
            - `turn.left(90)`, `turn.right(180)`: side, then degrees in brackets (up to 1080). It pivots on the foot
              that carries the weight (on both, if together); a free leg may gesture meanwhile. After it, "forward"
              is the new facing. `turn.b` turns to face the dancer of role b. `then:1 turn.right(360):1` is a
              pirouette in one beat.
            - **A jump: `jump`, `hop`, `leap`** — the word says which foot it LANDS on; it takes off from how the
              feet stood before it:

              | Word | Lands on | From both feet | From one foot |
              |---|---|---|---|
              | `jump` | both feet | a jump in place, a sauté, an échappé (`jump.apart`) | an assemblé |
              | `hop` | the foot it stands on; from both feet, the one whose leg its row does not throw out | a sissonne (the other leg in a shape as it lands; neither: SH2012) | a hop, a temps levé |
              | `leap` | the foot that carried no weight | (an error, SH2012: which foot?) | a running step, a jeté |

              A sissonne: `steps { together:2 then:1 hop.left(0.2m):1 }` with
              `rightLeg { skip:2 then:1 side.down(45):1 }`. Without a leg thrown out, put the weight on one foot
              first (`shift.left`: then `hop` lands on the left, `leap` on the right). Running is
              `rightFoot.fwd leap.fwd leap.fwd leap.fwd`; skipping `leftFoot.fwd hop.fwd rightFoot.fwd hop.fwd`.
              After the word, where it lands:


            """.ReplaceLineEndings("\n"));

        Table("Jump word", Vocabulary.JumpWords);

        sb.Append("""
              **A jump LANDS on its beat; its bend and flight are in the word before**, and the time that word
              gives it (up to a second) is how high it goes: `then:2 jump` is high, `then:1/2 jump` little. A
              quarter of a second gives 3 cm of air, half a second 10 cm. At 120, `together:3 jump` takes a whole
              second of the `together`; to stand 2 beats and then jump, write `together:2 then:1 jump`.
              **The height of a jump is how far the toes clear the floor** (the hips rise 4 to 9 cm more).
              **To make jumps alike whatever comes before them, write the height**: `hop.up(5cm)`,
              `jump.fwd(0.3m).up(20cm)`. A written height takes the time it needs (5 cm about 0.28 s, 10 cm
              0.44 s, 20 cm 0.69 s) and the body stands through the rest; with less time it rises what the time
              gives (warning SH2016). It lands at the height it took off from (the `height` row).
              A plain `jump` lands with the feet as they stood (crossed if crossed); `jump.change` lands mirrored
              (a changement). From one foot, `jump` lands with the feet under where the two of them were.
              The jump bends its own knees before take-off, as deep as it will go high: a plié the `height` row
              stands in is part of that bend, so the plié before a jump may be written or not.
              `jump@turn(right(180))` turns in the air. Jumps in a row: `jump jump jump`.
              **A jump lands in any stance a step can stand in: the foot and its step, last.**
              `jump.rightFoot.fwd(0.08m).across(0.13m)` lands in fifth wherever the feet were (an échappé closing:
              `jump.apart(0.5m) then jump.leftFoot.fwd(0.08m).across(0.13m)`); the feet land about the middle of
              where they took off (plus `jump.fwd(0.3m)…`, before the foot). `up(8cm)` and `beat` may stand before
              the foot or after its step.
              **`beat`: the legs beat in the air** (from a crossed stance): `jump.beat.up(12cm)` from fifth is an
              entrechat quatre, `jump.change.beat` a royale, `jump.change.beat(2).up(18cm)` an entrechat six (up to
              `beat(3)`). Give it 12 cm for one beat, 18 cm for two.
              `left` / `right` go to the dancer's own sides (`jump.right(0.25m)`); with `fwd` or `back`,
              diagonally. In the air both legs may take a shape; **a leg's row wins over `steps`**, so the leg a
              leap lands on is put `down` in its row on the landing beat (else SH2013), and the other leg stays as
              its row holds it until its `down`:
              ```shosa
              steps    { stand:1 shift.left:1 then:2 | leap.fwd(1.2m):2 then:2 | }  // off the left foot, onto the right at beat 4
              leftLeg  { skip:3 then:1/2 back:1/2 | then:2 down:2 | }              // behind in the air, on the floor beside the right at beat 6
              rightLeg { skip:3 then:1/2 fwd:1/2 | down:4 | }                      // in front in the air, down to land on at beat 4
              ```
            - `lift(0.4m)`: ONLY for a free body (`@free` on the event, or `free` on the dancer line; else SH1022):
              the feet hang 0.4 m above the floor until told otherwise; `lift(0.4m).fwd` (`.back`, `.left`,
              `.right`) also travels. `land` comes back to the floor.
            - `then`: nothing new; the feet stay, and the next step's foot sets out in its second half.

            ## Height: `height`

            How high the body stands on its feet is a row of its own, **kept until it is changed** — across
            steps, jumps and sections:


            """.ReplaceLineEndings("\n"));

        Table("Height", Vocabulary.Levels);

        sb.Append("""
            ```shosa
            height { straight:3 low(12cm):3 straight:3 }  // a demi-plié from straight legs: down through beats 0-3, up through 3-6
            height { { low(8cm) low } q q q }   // a bounce in a low stance
            height { mid high:2 mid }           // up onto the toes by beat 1, down again through beats 1-3
            height { straight }                 // a soldier at attention, a ballet dancer: straight legs, kept until changed
            ```

            - **It moves as a gesture does**: a plié or a rise is as slow as written; `then` to stay first.
            - `mid` stands on soft knees (12°), as a character stands about; `straight` on straight legs (back to
              `straight` after a plié, not `mid`). `high` is on the toes (demi-pointe), `pointe` on the tips of the
              toes; both feet rise (one foot on its toe: rest it there in its leg's row, `back.floor.bent(40)`).
            - `low` bends the knees, the hips 16 cm lower than standing straight on the same feet: a stance, a
              plié, not a squat. `low(8cm)` is slight, `low(40cm)` a deep crouch (up to `low(60cm)`).
            - The weight and the feet stay where they are. A row nobody wrote is `mid`. A pose may hold a height,
              and a pose's name in the row is its height.

            ### Sitting: `sit(0.45m)`

            `sit` is a height: the hips on a seat, the feet on the floor. The bracket is **how high the seat is**
            (a chair 0.45 m, which is `sit` alone; from 0.1 m to 0.8 m). The seat itself is not in the language.

            ```shosa
            steps  { leftFoot.fwd rightFoot.fwd stand:2 | then:4 | then:4 | then:4 | }      // two steps to the chair, the feet closed by beat 2
            height { mid:2 then:2 | sit(0.45m):4 | then:4 | then:2 mid:2 | }                 // down over beats 2-4, sitting until 12, up over beats 12-14
            torso  { up:4 | up:2 up.fwd(15):2 | then:1 up:3 | up:4 | }                       // sitting, a lean toward the other
            ```

            - It moves as every height does: the `then:2` before `sit` is sitting down. A second or so each way reads as a person.
            - **The feet stay**, and the hips go back and down from over them (the shins upright, the thighs
              level on a chair); the torso leans forward on the way by itself. Seated, the hips are about 0.45 m
              behind the middle of the feet: stand that far in front of where the seat is to be.
            - Seated, every other row says what it says standing. An unwritten arm rests its hand on the thigh.
            - **Do not move the feet while seated** (a step, a jump, `stand`: SH2024): stand up first (`mid`,
              `straight` or `low`). A free leg may still take a shape.
            - Not said: leaning on a chair's back or an armrest, crossed legs, feet off the floor on a stool.

            ## Annotations


            """.ReplaceLineEndings("\n"));

        Table("Annotation", Vocabulary.Annotations.Select(w => new Vocabulary.Word("@" + w.Name, w.Doc)).ToArray());

        sb.Append("""
            **`@` says how a part gets to its word, and what is done to the word — never the shape it arrives
            in** (that is the target's). `@turn(…)` is for steps and jumps. Several may follow one event, after
            its length and before its mark: `fwd.up(25):1@sharp!hit`, `kick:2@mirror@free`.

            ### A whole passage one way: the `quality` row

            To make a passage flow, or hit, say it once in a `quality` row beside the body's rows. Its words
            are the marks' names without `@`:

            ```
            lead {
              quality  { through:8 | sharp:4 smooth:4 | }
              rightArm { down:1 side:1 up:1 fwd.up(30):1 … }
              torso    { up:2 up.fwd(15):2 … }
            }
            ```

            - `through`: every word of the arms, legs, torso, head, hands and height is passed without stopping
              (legato); the part still stops at the last word and before a `then`. `sharp`: every word hit at the
              last moment. `linear`: constant speed. `smooth`: the default again.
            - It holds from its beat **until the row's next word**, across sections: one `quality { through }` at
              the top makes the whole dance flow. `then` and `skip` change nothing.
            - A word's own mark wins (`clap@sharp` still hits). It says nothing to `steps`, and is not written in
              a pose or a move.

            ## Roles and dancers

            A `role` owns choreography; a `dancer` is a body that performs it. One body: `role solo`,
            `dancer solo humanoid on solo`. Several:

            ```
            role lead
            role chorus
            dancer alice humanoid on lead   at 0 1
            dancer bob   humanoid on chorus at -1.5 0
            dancer carol humanoid on chorus at 1.5 0  mirror

            section Verse {
              lead   { steps { leftFoot.side stand rightFoot.side stand } }
              chorus { arms  { side.up:2 down:2 } }
            }

            form { Verse }
            score { dancer alice  dancer bob  dancer carol }
            ```

            - EVERY track sits inside a role's block; a track directly in a section is SH1003.
            - `dancer NAME humanoid on ROLE`, then any of, on the same line:
              `at X Z` (metres; x to stage left — the dancers' left, the RIGHT of the sheet; z toward the
              audience; where the feet stand TOGETHER before anything is written; `at 0 0` if not written),
              `facing front | back | stageLeft | stageRight` (or `left(30)` / `right(30)`; `front` if not written),
              `mirror` (left and right swapped, turns too), `delay N` (starts N beats late, a canon; the score
              grows by N), `free` (weight, gravity and speed limits never apply), `in SECTION …` (dances only
              there; elsewhere it stands as it was left).
            - A character for the preview: a VRM file in quotes after `humanoid`,
              `dancer alice humanoid "girl.vrm" on lead` (from the .shosa file's folder, or the editor's models
              folder, `shosa.models.folder`). It changes nothing of the movement or the exports.
              `height 1.5m` (0.1 to 5 m, `150cm` too): how tall the character is drawn, hair included; give
              dancers meant to be the same size the same height. (Not the `height` track.)
            - `sings PART`: the mouth sings the words of that part of the song (`music`), each syllable opening
              to its vowel on its beat (`dancer alice humanoid "girl.vrm" sings melody on lead`); the preview and
              `.vrma` move the mouth. A part nobody sings is SH1908.
            - `mic right | left | both`: a mic in that hand. While the dancer sings (by the phrase) the hand is at
              the mouth whatever that arm's row says (a word of it arriving then is SH2018); between phrases the
              arm dances its row with the mic. `both`: both hands while singing, the right between. Exports have
              the arm at the mouth but no mic.
            - `juggles balls | clubs | rings`: what its `juggle` row throws (see "Juggling"). Not with a mic (SH1043).
            - A first step already made moves one foot off `at`: `rightFoot.fwd(0.3m)` from `at 0 0` stands with
              the middle of the feet 0.15 m forward. To line up dancers in different stances, move each `at` back
              by half its stance.
            - Several dancers can dance one role. A dancer appears in the scores that list it.
            - Two face to face, 1 m apart: `dancer ann humanoid on a at -0.5 0 facing stageLeft` and
              `dancer ben humanoid on b at 0.5 0 facing stageRight`. Two fighters each with a foot forward
              (`leftFoot.fwd(0.3m)`) meet at 1 m (SH2007): start them 1.1 m apart or more.

            ## Formations: `formation` and `go`

            A **formation**, written once at the top level, says where each dancer stands; a dancer walks to its
            own place with one word of `steps`: `go.NAME`. The same word walks up to another dancer: `go.ROLE`.

            ```shosa
            role lead
            role wing
            dancer alice humanoid on lead at 0 0
            dancer bob   humanoid on wing at -1.2 0
            dancer carol humanoid on wing at 1.2 0

            formation vee  { alice at 0 0.8    bob at -1.2 -0.4   carol at 1.2 -0.4 }
            formation swap { alice at 0 -0.8   bob at 1.2 0       carol at -1.2 0 }

            section Verse {
              lead { steps { stand:4 | go.vee:4 | then:4 | go.swap:4 | then:4 | go.home:4 | } }
              wing { steps { stand:4 | go.vee:4 | then:4 | go.swap:4 | then:4 | go.home:4 | } }
            }
            ```

            - A formation names dancers (not roles), each with an `at` as on a dancer's line. A dancer who never
              goes to one may be left out. **`home` is every file's**: each dancer's own `at`.
            - `go.NAME` ARRIVES on its beat, the feet at standing width, and walks there through the word before:
              `stand:4 | go.vee:4 |` leaves at beat 0 and is there at beat 4; to stand 4 beats first,
              `stand:4 | then:4 | go.vee:4 |`.
            - **One row serves every dancer of a role: each goes to its OWN place.** A dancer the formation does
              not name is SH1045.
            - **The steps are made for it, and it ends facing as it faced.** Near, it walks facing so, a step a
              beat (forward, backward, or a grapevine sideways); far, it turns the way it goes, walks (two steps a
              beat if needed) and turns back. At 120, four beats walk about 1.5 m sideways, 2 m forward, 2.5 m turned.
            - `steps(N)` says how many steps. A step is at most 0.7 m and no faster than 1.8 m a second; longer
              is SH2026 (give the walk more time). To face another way on arriving, a `turn` after it.
            - The other rows go on through the walk; unwritten arms swing.
            - **Dancers whose ways cross go round each other by themselves**, each to its own right (0.7 m apart).
              `go.swap.front` / `.back` bow the way to the audience's side / upstage (0.5 m, or `front(0.8m)`);
              **`go.NAME.right` / `.left` bow it to the walker's own side** (`right(0.8m)`), so everybody walking
              on to the next one's place with the same word goes round ONE circle (give it 8 beats). A way so
              written is left as written. Where two still meet: SH2007.
            - As a row's FIRST word it is already made: the score begins with the dancer on that place.
            - It needs the weight on the feet (SH2025) and takes no `@turn`.
            - **`go.ROLE`: up to another dancer**, by its role (danced by one dancer, SH1021): `go.b` walks up
              to b and stands face to face with it, 0.9 m between the middles of their feet (a handshake's
              distance; `go.b(1.2m)`, 0.3 to 5), turned to it on arriving. b is where it stands when the walk
              ends; two who walk up to each other at once (`go.b` and `go.a`) meet half-way. The words after the
              name are as above (`go.b.left(0.5m)`, `steps(8)`). Then `b.hand` is in reach: a handshake is
              `steps { go.b:4 | then:4 | }` with `rightArm { down:4 | down:2 b.hand:2 | }`. A formation cannot
              take a role's name (SH1045).

            """.ReplaceLineEndings("\n"));

        Table("After the name", Vocabulary.GoWords);

        sb.Append("""
            ## Juggling: `juggle`

            A dancer whose line says `juggles balls` (or `clubs`, `rings`) throws in a `juggle` row, written in
            **siteswap**. `every` says how many beats from one throw to the next; it comes before the row's
            first pattern (SH1042) and holds until written again.

            ```
            dancer alice humanoid juggles balls on solo

            section Show {
              solo {
                juggle { every 1/2  3:4 | 531531 3 3 | 441441 3 3 | skip:2 (4,2x)* | }
                steps  { then:4 | leftFoot.side:2 together:2 | then:4 | then:4 | }
              }
            }
            ```

            - **A word with no length is its throws as written**, one throwing beat each (`531` at `every 1/2`
              is 3 throws, 3/2 beats; `3 3 3 531` = `333531`). **A word with a length is the pattern over and
              over for that long**: `3:8`, `531:3` (= 531 531 at `every 1/2`; `531:2` is 5 3 1 5).
            - Siteswap: each digit is a throw, the number of throwing beats until that ball is thrown again
              (a = 10 …). The hands alternate, right first (`@mirror`: left); odd numbers cross, even ones come
              back. `0` an empty hand, `1` a hand-across, `2` a hold. The balls are the average: `3` and `531`
              are three. `(a,b)`: both hands at once (right first; even numbers; two beats; `x` crosses);
              `(4,2x)*` is `(4,2x)(2x,4)`. `[ab]` throws two from one hand.
            - A pattern that cannot be juggled (`54`, an odd number in a pair) is SH1041. A pattern of another
              number of balls than the row began with is SH2019.
            - **The patterns of a row are one run of throws**: a pattern can follow another only when what is in
              the air fits it (`3` → `531` direct; `3` → `51` not): else SH2019, which suggests the throws to make
              the change. A word thrown once through or less is judged only by what is in the air before it.
              `skip` between patterns always works.
            - Throws go on evenly from word to word; bar lines count them as beats (at `every 1/2` in 4/4, eight
              throws a bar), and throws across a bar line are tied as any word is. `{ } q`, `%`, `verse` work too.
            - `skip:N`: no throwing; the balls are caught and held, and the arms dance their rows.
            - While a pattern is thrown both arms are the juggle row's (an arm's word arriving then is SH2021);
              legs, hips, torso and head dance their rows.
            - Height follows flight time: at 120 and `every 1/2` a 3 rises about 0.2 m, a 5 about 1 m. Higher
              than 3 m, or a throw every less than 0.12 s, is SH2020; rings and clubs need more air (at 120,
              `every 1`).
            - **Tricks**, on a pattern with `@`, change how the hands throw and catch, never what is thrown:
              `@mills` (Mills' Mess, the arms crossing), `@windmill`, `@reverse` (thrown outside over the top),
              `@tennis` (one ball over the top, to and fro), `@halfShower`, `@takeouts` (on a `423`),
              `@penguinCatch` (caught behind the hip; at 120 `every 1`), `@clawCatch` (snatched from above; at
              `every 1/2` a tempo of about 113–197, else SH2023), `@backThrow`, `@backCatch`, `@underThrow`
              (from under the thigh: lift that leg in its row by then, or SH2022). Behind the back, throw high
              enough to clear the shoulder (0.55 m) or SH2022. A throwing trick is every throw of the word, a
              catching one every catch; one throw is a word of one throw (`3:2 3:1/2@underThrow 3:3/2`).
              Not together (SH1010): `@penguinCatch` with `@clawCatch`, `@backThrow`, `@backCatch`,
              `@underThrow`; `@backThrow` with `@underThrow`; `@backCatch` with `@clawCatch` or `@mills`;
              `@windmill` with `@mills`, `@penguinCatch`, `@backThrow`, `@backCatch`, `@underThrow`; `@tennis`,
              `@halfShower`, `@takeouts` with each other, `@mills`, `@windmill` or `@reverse`; `@takeouts` with a
              catching trick.
            - The preview draws the balls; exported files have the arms only.

            ## Dancing to a song

            `music "song.lys"` names a song written in Lily# (a path from this file's folder). The dance takes
            its tempo, its time and the order of its sections from the song: **the song's form is the form, so
            this file writes none.**

            ```
            music "song.lys"                  // or: music "song.lys" score karaoke  (one of the song's scores)

            role solo
            dancer solo humanoid on solo

            section Verse  { solo { arms { side:4 | up:4 | } } }           // danced while the song plays its Verse
            section Chorus { solo { arms { clap:1 side:3 | % | % | % | } } }

            score { dancer solo }             // the whole song
            ```

            - **A section is danced during the song's section of the same name**, every time the song plays
              it, from one text per name (a second `section Chorus` is an error); what a later time does
              differently is a `verse 2 { … }`.
            - Shorter than the song's section, it stands still for the rest; longer is SH1903. A song's section
              this file lacks is stood through; a section the song lacks is never danced (SH1905).
            - **Do not write `time`** (SH1902): count bars in the song's time. **Do not work the song out of the
              `.lys`**: read it with `shosa song` (below), and `shosa check` prints where each section falls:
              ```
              score to song.lys: 97 beats, 48.5 s, 1 dancer
                Verse    0-49    upbeat of 1, then 8 bars from beat 1   24.5 s   at 120   6/8
                Chorus   49-97   8 bars                                 24 s     at 120   6/8
              ```
              The tempo counts the beat of the song's time (a 6/8 song marked 60 is 120 here; none is 120).
            - A song's section that begins with an upbeat is danced from its first bar line, and every beat
              after it is later by the upbeat.
            - **If the song changes tempo or time, the dance follows** (`check`: `at 120, 90 from beat 12`).
              After a change of time a bar has the new number of beats.
            - To change what the song gives: `tempo N` (what the song begins at; later tempos keep their
              proportion) or `tempo 75%`; `form { Chorus Verse Chorus }` (the song's section names; repeat signs
              too, no `tempo` or `time`: SH1035). So one file has the whole song and a practice cut:
              `form short { Chorus }` with `score practice { dancer solo  form short  tempo 75% }` (the unnamed
              score still needs no form: it follows the song). A score danced to a song may `loop` and be `inPlace`.
            - Do not write `music` unless you were given the song: without its file it is SH1901.

            ### Choreographing the words

            (How to plan a whole dance is the choreography guide: `shosa guide`, the tool `shosa_guide`.)

            **Before writing a dance to a song, read it with `shosa song song.lys`** (the tool `shosa_song`):
            ```
            song hello.lys: 4/4 at 128 (a beat is a crotchet), 16 bars, 64 beats, 30 s
              sections as played (…):
                Intro    bars 1-4     4 bars   beats 0-16    0-7.5 s
                Chorus   bars 5-12    8 bars   beats 16-48   7.5-22.5 s
              sung by: zunda (Zundamon), metan (Metan). …
                Intro: no words
                Chorus
                  bar 2 (beat 20)  zunda+metan: 1い 1.5は 2じ 2.5ま 3る 3.5よ~1.5   "いはじまるよ"
                  bar 7 (beat 40)  zunda+metan: / 1.5よ 2ろ 2.5し 3く 3.5ね~1.5   "よろしくね"
                  bar 8 (beat 44)  zunda: 1な 1.5の 2だ~1   "なのだ"
                  bar 8 (beat 44)  metan: 1で 1.5す 2わ~1   "ですわ"
            ```
            - Write one `section` per section listed, same name, as many bars.
            - `bar 2` is the section's second bar, `(beat 20)` the beat its bar line is on (the beats `check` and
              the sheet count). The number before a syllable is its beat in the bar, from 1, so the よ at 3.5 is
              beat 20 + 3.5 − 1 = 22.5. `~1.5` holds it; `/` says a rest of a beat or more comes before it.
            - **A gesture for a syllable is a word placed on its beat**: the words before it in the bar add up
              to its beat less 1 (for the よ: `rightArm { … | side:5/2 up:3/2 | }`).
            - A shape for a held syllable drifts through the hold unless a `then` follows it:
              `up:3/2 then:1 side`. To hold a last pose over a section's end, begin the next section's row with `then`.
            - Big shapes on held syllables and on the first syllable after a rest; steps and travelling in bars
              without words; a line's last syllable as a pose. Material used again is a `move` or `pose`.
            - Give the dancer of a part `sings PART`. Parts joined with `+` sing together (a mirrored unison suits
              them); where one sings alone, its dancer leads and the other answers or looks (`head { zunda.head }`).

            ## What the language cannot say (yet)

            Do not try to express these; mention them as a limitation instead.

            - Where the eyes look, the brows or the mouth on their own; a shrug. A finger's joints one by one.
            - "As far as it goes" (write the limit), a place on the other dancer's face, the path of an elbow in a hook.
            - Holding an object but a mic. Contact other than a hand at a place (an arm round a waist, linked
              elbows: put the hand on the `shoulder`).
            - Walking up to a thing (a door, a chair): a dancer walks by name to its place in a formation or up to
              another dancer (`go.b`); other ways are steps written and counted.
            - Weight on an elbow, a forearm, a shoulder alone or a hip; leaning on a chair; crossed legs.
            - A change of tempo or time in the middle of a section (a dance to a song follows its song).
            - A toe at a place on the other leg other than its ankle, shin, knee, thigh; a hand on the other
              side's leg or on a foot.
            - A foot that points or flexes while standing; a jump onto one foot with a beat; a cabriole; a
              foot that slides while carrying the weight (a moonwalk).

            ## Checking your work

            ```
            shosa check FILE            diagnostics, or "no problems"; every score with its length and sections, a first step already made, where each dancer ends; then every mark
            shosa check FILE --score Rage   one score only (`--score ""` the unnamed one)
            shosa check FILE --at 3,4.5,0.75s   also how the body is turned at those moments (beats; seconds with an `s`)
            shosa sheet FILE -o X.png   the movement on one image per score (X.png for the unnamed score, X-Idle.png …)
            shosa sheet FILE -o X.png --score Punch --step 0.5 --from 0 --to 4   one score, closer poses (--from/--to also in seconds: 0.5s)
            shosa sheet FILE -o X.png --view side   seen from stage left: a role facing front is in profile
            shosa clip FILE -o X.json   the solved movement as numbers: every joint at every frame
            ```

            What `check` prints for a file with a looping `score Idle` and a `score Patrol`:

            ```
            guard.shosa: no problems
              Idle: 8 beats, 4 s, 1 dancer
                Idle   0-8   2 bars   4 s   at 120   4/4
                guard loops on the spot
              Patrol: 12 beats, 6 s, 1 dancer
                March   0-8   2 bars   4 s   at 120   4/4
                Turn   8-12   1 bar   2 s   at 120   4/4
                guard ends 0.96 m to its left of where it began, turned 90° to its right
              Patrol !step at beat 1 = 0.5 s
            ```

            - Per dancer: `ends where it began`, or how far `forward` / `back` / `to its left` / `to its right`
              of there, by the way it faced at the start (the middle of the feet; a foot held up counts where it
              last stood). **Without `, turned N° …` it faces as it began.** A loop says `loops on the spot` or
              `travels 1 m forward each time round`. A score danced to a song is headed `NAME to song.lys: …`.
            - Marks come last, each after its score's name, with the section's play (`Attack, verse 2`) and the
              dancer (`(a)`) when there is more than one.
            - `--at` adds, per moment, score and dancer:
              ```
                Punch at beat 3 = 0.75 s: hips 20° left, shoulders 45° left, face 30° right and 10° up; bent: elbows 90° left, 15° right, knees 12° left, 10° right; feet: left on the floor, right on the floor
              ```
              The turns are from the way the feet face (`hips` and `shoulders` as written in their rows, `face`
              the head's bracket); `bent` is the number `bent(N)` writes (a straight limb reads about 4–5°; at
              `mid` the standing knees 12°; an unwritten or `down` arm 10°). Each foot is `on the floor`, `on its
              toes` or `N cm up`: ask a few moments to find a jump's take-off and landing. Between two words a
              part eases, so ask for a moment rather than working it out. A dancer whose feet do not face the
              front has `(the feet face 90° left of the front)` behind.
            - `shosa clip` writes `fps`, `joints` (names in order: `pelvis`, `chest`, `head`, `nose`,
              `leftShoulder`, `rightHand`, `leftAnkle` …) and, per figure, `frames`: x y z of every joint per
              frame, in metres (y up, z toward the audience, x toward stage left), and `angles` per frame (the
              numbers `check --at` says, named in `angleNames`; left and up positive). The frame of a moment is
              its seconds × `fps` (take the later frame). Standing upright the head's middle is at 1.72 m and the
              shoulders at 1.45 m.

            Diagnostics are `FILE(line,column): severity CODE: message`. SH0xxx is syntax, SH1xxx a word or a
            count that does not make sense, SH2xxx a movement the body cannot do: SH2002 a step longer than the
            leg; SH2003 too fast (a hand over 10 m/s, a foot over 12 m/s at the fastest moment, about 1.5 times
            an eased word's mean: a hand going 1 m needs at least 0.15 s, `@linear` 0.1 s); SH2004 both feet off
            the floor; SH2005 a loop that does not join; SH2006 a hand that cannot reach the other dancer;
            SH2007 two dancers in the same place; SH2009 two `&` rows turning the shoulders or hips at once;
            SH2010 shoulders the chest cannot turn to; SH2011 an elbow or knee pointed along its limb; SH2012 a
            hop with no leg thrown out, or a leap from both feet; SH2013 a foot `steps` puts down while its leg's
            row holds it up; SH2014 a bend or knee written on a leg sent down; SH2024 a foot moved while seated.
            The message says what to change.

            **The sheet**: poses numbered by beat from 0, left to right, then down — every half beat up to 8
            beats, every beat up to 32, every 2 beyond (every 3 in bars of 3, 6, 9 or 12 beats). **Anything
            shorter than that gap is invisible**, and a movement that comes round as often looks like standing
            still: look closer with `--step` and `--from` / `--to`. Bold numbers start a bar; a section's name
            stands in purple at its first pose; the tempo and time are under the first pose (`4=120 4/4`).
            **Left limbs are blue, right limbs red.** The camera is in front and a little to stage left, so a
            role facing front shows its left on the right; punches, kicks, bows and nods straight ahead are
            foreshortened (judge them with `--view side`), and bent knees can look straighter than they are (read
            `check --at`). **Under each pose the role is drawn from above** (audience at the bottom): the grey line
            the hips (a dark dot at each end), the blue and red line the shoulders, the ring the head with its
            nose — which way it faces, how the shoulders turn from the hips, to about ±10°. Under the poses is
            the floor from above: the path of the hips, the footprints, the start as a ring. **Travel is seen
            only on the floor.** Always look at the sheet: a file with no diagnostics can still be the wrong
            movement (a mirrored arm, a step the wrong way).

            ## Rules and gotchas

            - Never leave out `role`, `dancer`, `section`, `form` or `score`; every track is inside a role's block.
            - A word is AT its target ON its beat, and stays its length. The way there is in the word BEFORE:
              `arms { down:4 side }` takes four beats. To stay and then go: `down:3 then side`.
            - A score starts IN its first words: there is no `:0`.
            - A definition without a length takes its defined length; write the length when counting.
            - Limbs say `side` / `across`; torso and head `left` / `right`. A foot is `leftFoot` / `rightFoot`.
            - **A number is always in brackets, after the word it belongs to**: `fwd.left(30)`, `up.fwd(10)`,
              `left(20)`, `turn.left(90)`, `bent(40)`, `leftFoot.fwd(0.3m)`. Metres carry their unit.
            - Every direction is measured from the way the feet face, level; `.body` from the chest.
            - The target is where a part arrives and in what shape; `@` is only how. Write target, length, `@`, mark.
            - A step is measured from the other foot. Opposite targets need one between.
            - A leg gesture ends with `down` and never overlaps a step.
            - `height`, `turnout`, `hips`, `shoulders`, `hands` and `face` are kept until changed, across sections.
            - `jump` lands on both feet, `hop` on the foot it stands on, `leap` on the other.
            - `body` takes only your poses and moves, `then` and `skip`.
            - Count every bar and write the `|`. An event across a bar line is tied: `kick:2~ | :1`.
            - Again: `{ … } q` for a few events, `%` for a bar, `|: A :|` in the form for sections.

            """.ReplaceLineEndings("\n"));

        return sb.ToString();
    }
}
