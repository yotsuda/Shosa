using System.Text.Json.Nodes;
using Shosa.Core.Ai;
using Xunit;

namespace Shosa.Tests;

/// <summary>`shosa mcp`: Shosa's tools for an AI app outside VS Code, as an MCP server on stdio (DESIGN.md 144).</summary>
public class McpServerTests
{
    private static JsonNode Call(string method, object? @params = null, int id = 1)
    {
        string line = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
            ["params"] = @params is null ? new JsonObject() : JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(@params)),
        }.ToJsonString();
        string answer = McpServer.Answer(line)!;
        return JsonNode.Parse(answer)!;
    }

    private static JsonArray Tool(string name, object arguments) =>
        Call("tools/call", new { name, arguments })["result"]!["content"]!.AsArray();

    private static string Walk()
    {
        string folder = Path.Combine(Path.GetTempPath(), "shosa-mcp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "walk.shosa");
        File.WriteAllText(file, Samples.Walk);
        return file;
    }

    [Fact]
    public void Initialize_answers_with_the_tools_and_what_Shosa_is()
    {
        var result = Call("initialize", new { protocolVersion = "2024-11-05", capabilities = new { }, clientInfo = new { name = "test", version = "1" } })["result"]!;
        Assert.Equal("2024-11-05", result["protocolVersion"]!.GetValue<string>());
        Assert.Equal("shosa", result["serverInfo"]!["name"]!.GetValue<string>());
        Assert.NotNull(result["capabilities"]!["tools"]);
        Assert.Contains("shosa_grammar", result["instructions"]!.GetValue<string>());
        // A version it does not speak is answered with the newest.
        Assert.Equal("2025-06-18", Call("initialize", new { protocolVersion = "1999-01-01" })["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public void Lists_five_tools_and_no_edit()
    {
        var tools = Call("tools/list")["result"]!["tools"]!.AsArray();
        Assert.Equal(["shosa_grammar", "shosa_guide", "shosa_check", "shosa_song", "shosa_sheet"], tools.Select(t => t!["name"]!.GetValue<string>()));
        Assert.All(tools, t => Assert.Equal("object", t!["inputSchema"]!["type"]!.GetValue<string>()));
    }

    [Fact]
    public void Notifications_get_no_answer_and_bad_lines_an_error()
    {
        Assert.Null(McpServer.Answer("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        Assert.Equal(-32700, JsonNode.Parse(McpServer.Answer("{ not json")!)!["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32601, Call("resources/list")["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public void Grammar_ends_with_how_to_work_with_these_tools()
    {
        string grammar = Tool("shosa_grammar", new { })[0]!["text"]!.GetValue<string>();
        Assert.StartsWith(Shosa.Core.Output.GrammarDoc.Render(), grammar);
        Assert.Contains("# Working with these tools", grammar);
        Assert.DoesNotContain("shosa_edit", grammar[Shosa.Core.Output.GrammarDoc.Render().Length..]);
    }

    [Fact]
    public void Check_reads_the_file_and_says_what_next()
    {
        string file = Walk();
        string check = Tool("shosa_check", new { file })[0]!["text"]!.GetValue<string>();
        Assert.Contains("walk.shosa: no problems", check);
        Assert.Contains("shosa_sheet", check);

        File.WriteAllText(file, Samples.Walk.Replace("side:2", "sid:2"));
        string broken = Tool("shosa_check", new { file })[0]!["text"]!.GetValue<string>();
        Assert.Contains("error", broken);
        Assert.Contains("in the file, and check again", broken);

        File.WriteAllText(file, Samples.Walk);
        Assert.Contains("'at' takes beats", Tool("shosa_check", new { file, at = "2,x" })[0]!["text"]!.GetValue<string>());
        // A beat sent as a number is read as the command line's text.
        Assert.DoesNotContain("'at' takes beats", Tool("shosa_check", new { file, at = 2 })[0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void A_missing_file_is_an_error_that_says_to_write_it()
    {
        var result = Call("tools/call", new { name = "shosa_check", arguments = new { file = Path.Combine(Path.GetTempPath(), "nobody-here.shosa") } })["result"]!;
        Assert.True(result["isError"]!.GetValue<bool>());
        Assert.Contains("Write it first", result["content"]![0]!["text"]!.GetValue<string>());
        Assert.True(Call("tools/call", new { name = "shosa_edit", arguments = new { } })["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public void Sheet_returns_an_image_and_writes_it_to_a_file()
    {
        string file = Walk();
        var content = Tool("shosa_sheet", new { file, step = 2 });
        var image = Assert.Single(content, part => part!["type"]!.GetValue<string>() == "image")!;
        Assert.Equal("image/png", image["mimeType"]!.GetValue<string>());
        byte[] png = Convert.FromBase64String(image["data"]!.GetValue<string>());
        Assert.Equal(0x89, png[0]);
        string said = content.Select(p => p!["text"]?.GetValue<string>() ?? "").First(t => t.Contains("The image follows"));
        Assert.True(File.Exists(said[(said.IndexOf("the file ", StringComparison.Ordinal) + "the file ".Length)..]));
        Assert.Contains("'view' takes", Tool("shosa_sheet", new { file, view = "above" })[0]!["text"]!.GetValue<string>());
    }
}
