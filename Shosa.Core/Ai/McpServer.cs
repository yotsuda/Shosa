using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shosa.Core.Motion;
using Shosa.Core.Music;
using Shosa.Core.Output;
using Shosa.Core.Semantics;

namespace Shosa.Core.Ai;

/// <summary>
/// <c>shosa mcp</c>: Shosa's tools for a language model outside VS Code's chat (Claude Code, Codex, Gemini CLI,
/// the desktop chats), as an MCP server on stdio. JSON-RPC 2.0, one message a line, after Lily#'s
/// <c>lysc mcp</c>. The same tools as the extension's for Copilot (editors/vscode/src/tools.ts) but
/// <c>shosa_edit</c>: an app with its own tools for files writes the .shosa itself, and the files are read
/// from the disk. DESIGN.md 144.
/// </summary>
public static class McpServer
{
    /// <summary>The protocol versions this server speaks; a client asking another is answered the newest.</summary>
    private static readonly string[] Versions = ["2025-06-18", "2025-03-26", "2024-11-05"];

    /// <summary>What a client puts before the model: what Shosa is, and where to begin.</summary>
    public const string Instructions =
        "Shosa is a language in which the movement of humanoid characters (a dance, a dance to a song, an attack combo, an idle, a gesture) "
        + "is written as text in a .shosa file and compiled to an animation (glTF, VRM Animation, BVH) and a 3D preview in VS Code. "
        + "It is new and you do not know it: before writing or changing a .shosa file, read the whole grammar with shosa_grammar. "
        + "To choreograph a dance longer than a few bars read shosa_guide too; to dance to a Lily# song (.lys) call shosa_song with it first. "
        + "Write the .shosa file with your own tools for files, then call shosa_check after every change until it says 'no problems', "
        + "and look at the movement with shosa_sheet.";

    public static string Help => """
        Usage: shosa mcp

        Serves Shosa's tools for a language model — the grammar, the choreography guide, the
        check of a .shosa file, the song a dance is written to, and the picture of the movement —
        as an MCP server on standard input and output. Register it with an AI app as a stdio
        server, for example:

          claude mcp add --scope user shosa -- <path of shosa> mcp
        """;

    public static int Run(Stream input, Stream output)
    {
        var reader = new StreamReader(input, new UTF8Encoding(false));
        var writer = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        while (reader.ReadLine() is { } line)
        {
            if (line.Trim().Length == 0)
                continue;
            if (Answer(line) is { } answer)
                writer.WriteLine(answer);
        }
        return 0;
    }

    /// <summary>The answer to one message, or null for a notification.</summary>
    public static string? Answer(string line)
    {
        JsonNode? message;
        try
        {
            message = JsonNode.Parse(line);
        }
        catch (JsonException)
        {
            return Error(null, -32700, "Parse error");
        }
        if (message is not JsonObject request)
            return Error(null, -32600, "Invalid Request");
        JsonNode? id = request["id"]?.DeepClone();
        if (id is null)
            return null;   // a notification: notifications/initialized, notifications/cancelled
        try
        {
            string method = request["method"]?.GetValue<string>() ?? "";
            JsonObject @params = request["params"] as JsonObject ?? [];
            return method switch
            {
                "initialize" => Result(id, Initialize(@params)),
                "ping" => Result(id, new JsonObject()),
                "tools/list" => Result(id, ToolsList()),
                "tools/call" => Result(id, ToolsCall(@params)),
                _ => Error(id, -32601, $"Method not found: {method}"),
            };
        }
        catch (Exception e)
        {
            return Error(id, -32603, e.Message);
        }
    }

    private static JsonObject Initialize(JsonObject @params)
    {
        string asked = @params["protocolVersion"]?.GetValue<string>() ?? Versions[0];
        return new JsonObject
        {
            ["protocolVersion"] = Versions.Contains(asked) ? asked : Versions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
            ["serverInfo"] = new JsonObject { ["name"] = "shosa", ["version"] = typeof(McpServer).Assembly.GetName().Version?.ToString(3) ?? "0" },
            ["instructions"] = Instructions,
        };
    }

    // ---- The tools. The descriptions are the extension's for Copilot (package.json), but for writing the file.

    private sealed record Tool(string Name, string Description, string Schema);

    private const string FileProperty = """
        "file": { "type": "string", "description": "The .shosa file: its full path (or its path from the current folder)." }
        """;
    private const string ScoreProperty = """
        "score": { "type": "string", "description": "The name of the one score (as shosa_check lists them). Without it, every score." }
        """;

    private static readonly Tool[] Tools =
    [
        new("shosa_grammar",
            "Returns the complete grammar of Shosa, a language in which the movement of a humanoid character (a dance, an attack combo, an idle, a gesture, a walk) is written as text in a .shosa file and compiled to an animation (glTF, VRM Animation, BVH). Shosa is new and you do not know it: ALWAYS call this once before you write or change any .shosa file, or answer a question about the language, and read all of it. A word that is not in it does not exist; never guess. The result ends with how to work with these tools (shosa_check, shosa_sheet). Takes no input.",
            """{ "type": "object", "properties": {} }"""),
        new("shosa_guide",
            "Returns how to choreograph a whole dance in Shosa (a .shosa file), after the grammar (shosa_grammar) says how each thing is written: the plan to make first (the styles, every section's role and energy, the motifs, the floor, the accents), how to write a long song in good time (a section a step, a song's repeated roles as moves), what keeps a dance from being one pattern, and the vocabulary files — Shosa's own poses and moves of a style, used by name after `using \"shosa:pop\"` (basics, idol, pop, jazz, ballet), each with what it is and where it fits. ALWAYS call this before choreographing a dance longer than a few bars, a dance to a song above all, and choose its moves from the vocabulary files. Takes no input.",
            """{ "type": "object", "properties": {} }"""),
        new("shosa_check",
            "Compiles a .shosa file (Shosa: character movement as text) as it is saved, and returns what the compiler says: a line 'FILE(line,column): severity CODE: message' for each problem, or 'no problems'; then every score with its beats, seconds and dancers, each section with its beats, bars, seconds, tempo and time, and every mark (!hit) with its beat and second. Call it after EVERY change to a .shosa file and fix until it says 'no problems'. Take lengths and times from this report instead of computing them. To know how the body is turned at a moment (hips, shoulders and face, in degrees from the way the feet face; how far each elbow and knee is bent), pass 'at' instead of computing angles from joint positions. If you have not read the grammar in this conversation, call shosa_grammar first.",
            $$"""
            { "type": "object", "properties": {
              {{FileProperty}},
              {{ScoreProperty}},
              "at": { "type": "string", "description": "Moments to say how each dancer's body is turned at: beats, or seconds with an s, with commas between (\"3,4.5\" or \"0.75s\"). The same as `shosa check FILE --at`." }
            }, "required": ["file"] }
            """),
        new("shosa_song",
            "Reads a Lily# song (.lys) the way a Shosa dance is written to it, or the song a .shosa file names with `music`: its time and tempo (or that it keeps a recording's beats), every section as played with its bars, beats and seconds, the song's parts that sing, and the words bar by bar, each syllable after the beat of its bar it falls on (from 1), held syllables with ~N and breaths with /. Call it BEFORE choreographing a song, and write each `section` of the dance with the song's section names and bar counts; put a move on a word by its bar and beat (a word stands where the body arrives, so a gesture written on beat 3 is made on the syllable at 3). Use the part names it lists in `dancer … sings PART`. Take bars, beats and seconds from this report instead of reading the .lys.",
            """
            { "type": "object", "properties": {
              "file": { "type": "string", "description": "The song (.lys) or a dance danced to one (.shosa): its full path (or its path from the current folder)." },
              "score": { "type": "string", "description": "For a .lys with several scores, the one the dance names (`music \"song.lys\" score NAME`). Without it, the unnamed one." }
            }, "required": ["file"] }
            """),
        new("shosa_sheet",
            "Draws the movement a .shosa file compiles to and returns it as an image for you to look at: for each score, the figures' pose at every beat from left to right (left limbs blue, right limbs red) and their path over the floor from above. Call it after shosa_check says 'no problems', and LOOK at the image of every score you changed: no diagnostics does not mean the right movement. A file with several scores returns an image for each; pass 'score' for one. Movement shorter than a beat falls between the poses: pass 'step' (0.25 or 0.5) with 'from' and 'to'. A punch, a kick or a bow straight ahead does not show from the front: pass 'view': 'side'.",
            $$"""
            { "type": "object", "properties": {
              {{FileProperty}},
              {{ScoreProperty}},
              "step": { "type": "number", "description": "Beats between two poses. Without it, one beat (three in 6/8, 9/8 and 12/8)." },
              "from": { "type": ["number", "string"], "description": "The beat to begin at, or seconds as a string with an s (\"0.5s\"). Without it, 0." },
              "to": { "type": ["number", "string"], "description": "The beat to end at, or seconds as a string with an s (\"2s\"). Without it, the end." },
              "view": { "type": ["string", "number"], "description": "Where the figures are seen from: \"front\" (the default, a little from the side), \"side\" (from stage left), \"back\", or degrees round from the front." }
            }, "required": ["file"] }
            """),
    ];

    /// <summary>The tools' names, as a client calls them.</summary>
    public static IReadOnlyList<string> Names => [.. Tools.Select(t => t.Name)];

    private static JsonObject ToolsList() => new()
    {
        ["tools"] = new JsonArray([.. Tools.Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name,
            ["description"] = t.Description,
            ["inputSchema"] = JsonNode.Parse(t.Schema),
        })]),
    };

    private static JsonObject ToolsCall(JsonObject @params)
    {
        string name = @params["name"]?.GetValue<string>() ?? "";
        JsonObject arguments = @params["arguments"] as JsonObject ?? [];
        string? Said(string key) => arguments[key] is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;
        double? Number(string key) => arguments[key] is JsonValue value && value.TryGetValue<double>(out var d) ? d : null;
        // A model may send a beat as a number where the command line's text is wanted.
        string? Text(string key) => Said(key) ?? (Number(key) is { } d ? d.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);

        JsonArray content;
        bool failed = false;
        switch (name)
        {
            case "shosa_grammar":
                content = Texts(GrammarDoc.Render() + HowToWork);
                break;
            case "shosa_guide":
                content = Texts(ChoreographyDoc.Render());
                break;
            case "shosa_check":
                content = OnFile(Said("file"), out failed, (path, text) => Texts(Check(path, text, Said("score"), Text("at"))));
                break;
            case "shosa_song":
                content = OnFile(Said("file"), out failed, (path, text) => Texts(SongReport.Read(path, text, Said("score"), out string? why) is { } song
                    ? string.Join("\n", SongReport.Lines(song.Song, song.Label))
                    : why ?? "There is no song to read."));
                break;
            case "shosa_sheet":
                content = OnFile(Said("file"), out failed, (path, text) => Sheet(path, text, Said("score"), Number("step"), Text("from"), Text("to"), Text("view")));
                break;
            default:
                content = Texts($"No such tool: {name}. The tools are {string.Join(", ", Names)}.");
                failed = true;
                break;
        }
        return new JsonObject { ["content"] = content, ["isError"] = failed };
    }

    /// <summary>A tool's answer about a file: what it says of the file's saved text, or why it cannot be read.</summary>
    private static JsonArray OnFile(string? file, out bool failed, Func<string, string, JsonArray> answer)
    {
        failed = true;
        if (string.IsNullOrWhiteSpace(file))
            return Texts("Give \"file\": the full path of the file.");
        string path = Path.GetFullPath(file);
        if (!System.IO.File.Exists(path))
            return Texts($"There is no file {path}. Write it first (the whole file, starting from \"A complete file\" in the grammar), then call this again.");
        failed = false;
        return answer(path, System.IO.File.ReadAllText(path));
    }

    private static ShosaCompilation Compile(string path, string text, string? score) =>
        ShosaCompilation.Compile(text, score, new SongReader(Path.GetDirectoryName(path) ?? ".").Read, UsingSource.For(path));

    /// <summary>What `shosa check FILE [--score] [--at]` prints, and what to do next (as the extension's shosa_check says).</summary>
    private static string Check(string path, string text, string? score, string? at)
    {
        IReadOnlyList<(double, bool)> moments = [];
        if (at is not null)
        {
            if (CheckReport.Moments(at, out string? wrong) is not { } asked)
                return $"'at' takes beats, or seconds with an s, with commas between (\"3,4.5\" or \"0.75s\"), not '{wrong}'.";
            moments = asked;
        }
        var compilation = Compile(path, text, score);
        string report = string.Join("\n", CheckReport.Problems(compilation, text, Path.GetFileName(path))
            .Concat(CheckReport.Scores(compilation, Path.GetFileName(path))).Concat(CheckReport.At(compilation, moments)));
        return report + (report.Contains(": no problems", StringComparison.Ordinal)
            ? "\n\nNo diagnostics does not mean the right movement: look at it with the tool shosa_sheet."
            : "\n\nFix every line above that says \"error\" (the message says what to change) in the file, and check again. If a word is refused, it is not in the grammar (tool shosa_grammar): do not try spellings.");
    }

    /// <summary>What `shosa sheet FILE` draws: an image a score, written to a file the user can open too.</summary>
    private static JsonArray Sheet(string path, string text, string? score, double? step, string? from, string? to, string? view)
    {
        double? degrees = view switch
        {
            null or "front" => ContactSheet.FrontView,
            "side" => 90,
            "back" => 180,
            _ => double.TryParse(view, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : null,
        };
        if (degrees is null)
            return Texts($"'view' takes front, side, back or a number of degrees, not '{view}'.");
        var compilation = Compile(path, text, score);
        string problems = string.Join("\n", CheckReport.Problems(compilation, text, Path.GetFileName(path)));
        var clips = compilation.Clips.Where(clip => clip.Figures.Count > 0 && clip.TotalBeats > 0).ToList();
        if (clips.Count == 0)
            return Texts(problems + "\n\nThere is no movement to draw" + (score is null ? "" : $" in a score named '{score}'") + ". Call shosa_check and fix what it says first.");

        string folder = Path.Combine(Path.GetTempPath(), "shosa-sheets");
        Directory.CreateDirectory(folder);
        var content = new JsonArray();
        if (problems.Length > 0 && !problems.Contains(": no problems", StringComparison.Ordinal))
            content.Add(TextPart(problems));
        foreach (var clip in clips)
        {
            double? Moment(string? said) => said is not null && CheckReport.Moments(said, out _) is [var (value, seconds)]
                ? seconds ? TempoMap.Beat(TempoMap.Of(clip.Tempos, clip.Tempo), value) : value
                : null;
            byte[] png = ContactSheet.Render(clip, step, Moment(from) ?? 0, Moment(to), degrees.Value).ToPng();
            string saved = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + (clip.Name == "" ? "" : "-" + clip.Name) + ".png");
            System.IO.File.WriteAllBytes(saved, png);
            content.Add(TextPart($"{(clip.Name == "" ? "the score" : $"score {clip.Name}")}: {clip.TotalBeats} beats. The image follows; it is also the file {saved}"));
            content.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(png), ["mimeType"] = "image/png" });
        }
        content.Add(TextPart("How to read a sheet is under \"Checking your work\" in the grammar: a pose per beat from left to right, the beat under it, "
            + "left limbs blue and right limbs red, the floor from above below. Compare each pose with what the user asked for."));
        return content;
    }

    /// <summary>After the grammar: the way of working it does not say, since it is these tools'.</summary>
    private static string HowToWork => $"""


        ---

        # Working with these tools

        0. To choreograph a dance longer than a few bars, read the tool shosa_guide first: how to plan it and write it a section at a time, and the vocabulary files (using "shosa:pop" …) to take poses and moves from. To dance to a song (a .lys), call the tool shosa_song with it first, and write the dance as "Choreographing the words" above says: its section names and bar counts, the moves on its words by bar and beat, "sings PART" on the dancer line for the parts that sing.
        1. Write the .shosa file with your own tools for files: for a new file, the whole of it, starting from "A complete file" above; for a change, the lines that change. Use only words that are above.
        2. After every change call the tool shosa_check with the file. Fix until its first line says "no problems". Take lengths, bars, seconds and the times of marks from its report; do not compute them.
        3. Call the tool shosa_sheet with the file and LOOK at the image of every score you changed (left limbs blue, right limbs red). No diagnostics does not mean the right movement. For anything shorter than a beat pass "score" and "step": 0.25; for a punch, a kick or a bow straight ahead pass "view": "side".
        4. The user watches the movement in VS Code with the Shosa extension: open the .shosa file and the preview beside it (the button at the top right of the editor). Say so when the file is ready.
        5. To write the movement for a game engine, run: {Program()} gltf FILE --combined -o NAME.glb (every score an animation in one file), or vrma FILE / bvh FILE in place of gltf. Never edit those outputs; change the .shosa and write them again.
        If a movement the user asks for cannot be said with the words above, say so instead of approximating in silence.
        """;

    /// <summary>The command line's name for this program: its path, quoted where it holds a space.</summary>
    private static string Program()
    {
        string path = Environment.ProcessPath is { } p && Path.GetFileNameWithoutExtension(p).Equals("shosa", StringComparison.OrdinalIgnoreCase) ? p : "shosa";
        return path.Contains(' ') ? $"\"{path}\"" : path;
    }

    private static JsonObject TextPart(string text) => new() { ["type"] = "text", ["text"] = text };
    private static JsonArray Texts(string text) => new(TextPart(text));

    /// <summary>Written as it reads: a guide's words unescaped.</summary>
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Result(JsonNode id, JsonNode result) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString(Json);

    private static string Error(JsonNode? id, int code, string text) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = text } }.ToJsonString(Json);
}
