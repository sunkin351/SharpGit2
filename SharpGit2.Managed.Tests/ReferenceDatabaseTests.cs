using System.Diagnostics.CodeAnalysis;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed.Tests;

public class ReferenceDatabaseTests
{
    [StringSyntax("regex")]
    private const string _ReferenceLogSerializationTest_Pattern
        = "^[0-9a-fA-F]{40} [0-9a-fA-F]{40} John Doe <johndoe@unknown.com> \\d+ [+-]\\d{4}\n$";
    
    [Fact]
    public void ReferenceLogSerializationTest()
    {
        GitObjectID oldId = default(GitObjectID) with { IdType = GitObjectIDType.SHA1 }, newId = oldId;
        GitSignature signature = new GitSignature("John Doe", "johndoe@unknown.com", DateTimeOffset.Now);
        
        Random.Shared.NextBytes(oldId.Id);
        Random.Shared.NextBytes(newId.Id);

        using (var buffer = new ArrayPoolBufferWriter<char>())
        {
            GitReferenceDatabaseFileSystemBackend.SerializeReflogEntry(buffer, in oldId, in newId, signature, null);
        
            Assert.Matches(_ReferenceLogSerializationTest_Pattern, buffer.WrittenSpan.ToString());
        }

        var writer = new StringWriter();
        
        GitReferenceDatabaseFileSystemBackend.SerializeReflogEntry(writer, in oldId, in newId, signature, null);
        
        Assert.Matches(_ReferenceLogSerializationTest_Pattern, writer.GetStringBuilder().ToString());
    }

    [Theory(DisplayName = "Reflog entries always carry a timezone, including +0000")]
    [InlineData(0, "+0000")]
    [InlineData(90, "+0130")]
    [InlineData(-330, "-0530")]
    public void ReferenceLogSerializationWritesTimezone(int offsetMinutes, string timezone)
    {
        GitObjectID oldId = default(GitObjectID) with { IdType = GitObjectIDType.SHA1 }, newId = oldId;
        ((Span<byte>)oldId.Id).Fill(0xAA);
        ((Span<byte>)newId.Id).Fill(0xBB);

        var signature = new GitSignature(
            "John Doe",
            "johndoe@unknown.com",
            DateTimeOffset.FromUnixTimeSeconds(1700000000).ToOffset(TimeSpan.FromMinutes(offsetMinutes)));

        string expected = $"{new string('a', 40)} {new string('b', 40)} John Doe <johndoe@unknown.com> 1700000000 {timezone}\tmessage\n";

        using (var buffer = new ArrayPoolBufferWriter<char>())
        {
            GitReferenceDatabaseFileSystemBackend.SerializeReflogEntry(buffer, in oldId, in newId, signature, "message");
            Assert.Equal(expected, buffer.WrittenSpan.ToString());
        }

        var writer = new StringWriter();
        GitReferenceDatabaseFileSystemBackend.SerializeReflogEntry(writer, in oldId, in newId, signature, "message");
        Assert.Equal(expected, writer.ToString());
    }

    [Theory(DisplayName = "Reflog entries with long names and emails are written in full")]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(1000)]
    public void ReferenceLogSerializationHandlesLongSignatures(int length)
    {
        GitObjectID oldId = default(GitObjectID) with { IdType = GitObjectIDType.SHA1 }, newId = oldId;

        string name = new('N', length), email = new string('e', length) + "@example.com";
        var signature = new GitSignature(name, email, DateTimeOffset.FromUnixTimeSeconds(1700000000));

        string expected = $"{new string('0', 40)} {new string('0', 40)} {name} <{email}> 1700000000 +0000\n";

        using (var buffer = new ArrayPoolBufferWriter<char>())
        {
            GitReferenceDatabaseFileSystemBackend.SerializeReflogEntry(buffer, in oldId, in newId, signature, null);
            Assert.Equal(expected, buffer.WrittenSpan.ToString());
        }

        var writer = new StringWriter();
        GitReferenceDatabaseFileSystemBackend.SerializeReflogEntry(writer, in oldId, in newId, signature, null);
        Assert.Equal(expected, writer.ToString());
    }
}