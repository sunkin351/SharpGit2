using SharpGit2.Managed.Config.Backend;

namespace SharpGit2.Managed.Tests;

public class ParsingTests
{
    [Fact]
    public void SimpleTest()
    {
        using var reader = new StringReader(
            """
            [core "hwnw"]
            eof = true # this is a test comment
            my-var = xkcd ; this is another comment

            [core]
            worktree = C:/XK\
            CD/Hello-World
            """);

        using var parser = new GitConfigParser(reader, "./internal.config");

        var data = new Dictionary<string, Dictionary<string, string?>>
        {
            { "core.hwnw", new Dictionary<string, string?> { { "eof", "true" }, { "my-var", "xkcd" } } },
            { "core", new Dictionary<string, string?> { { "worktree", "C:/XKCD/Hello-World" } } }
        };

        var callbacks = new SimpleTest_Callbacks(data);

        parser.Parse(callbacks);

        callbacks.AssertAllEncountered();
    }

    private class SimpleTest_Callbacks : GitConfigParser.ICallbacks
    {
        private readonly Dictionary<string, Dictionary<string, string?>> _expected;
        private readonly HashSet<string> _encountered = [];
        private string? lastSection;

        public SimpleTest_Callbacks(Dictionary<string, Dictionary<string, string?>> expected)
        {
            this._expected = expected;
        }

        public void Clear()
        {
            this._encountered.Clear();
            this.lastSection = null;
        }

        public void AssertAllEncountered()
        {
            foreach (string key in this._expected.SelectMany(x => (IEnumerable<string>)
                         [x.Key, .. x.Value.Keys.Select(y => $"{x.Key}.{y}")]))
            {
                Assert.Contains(key, this._encountered);
            }
        }

        public void OnComment(GitConfigParser parser, ReadOnlySpan<char> line)
        {
        }

        public void OnEndOfFile(GitConfigParser parser, string currentSection)
        {
        }

        public void OnSection(GitConfigParser parser, string currentSection, ReadOnlySpan<char> line)
        {
            Assert.Contains(currentSection, this._expected);

            this._encountered.Add(currentSection);
            this.lastSection = currentSection;
        }

        public void OnVariable(
            GitConfigParser parser,
            string? currentSection,
            string variableName,
            string? variableValue,
            ReadOnlySpan<char> line)
        {
            Assert.Contains(currentSection, this._encountered!);
            Assert.Equal(this.lastSection, currentSection);
            Assert.True(this._expected.TryGetValue(currentSection!, out var x));

            Assert.Contains(variableName, x);
            Assert.Equal(x[variableName], variableValue);

            Assert.True(this._encountered.Add($"{currentSection}.{variableName}"));
        }
    }

    [Theory]
    [InlineData(["\nhello \twor\b\"ld!\\", "\\nhello \\twor\\b\\\"ld!\\\\"])]
    [InlineData(["Hello World!", "Hello World!"])]
    public void CharacterEscapeTest(string value, string expected)
    {
        Assert.Equal(expected, GitConfigFileBackend.EscapeValue(value));
    }
}