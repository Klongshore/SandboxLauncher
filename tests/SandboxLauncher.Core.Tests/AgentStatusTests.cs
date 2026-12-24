using SandboxLauncher.Core.Sandbox;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class AgentStatusTests
{
    [TestMethod]
    [DataRow("Starting", AgentPhase.Starting)]
    [DataRow("TakingBeforeSnapshot", AgentPhase.TakingBeforeSnapshot)]
    [DataRow("Watching", AgentPhase.Watching)]
    [DataRow("ReportWritten", AgentPhase.ReportWritten)]
    [DataRow("Failed", AgentPhase.Failed)]
    public void KnownWord_Parsed_IsThatPhase(string text, AgentPhase expected)
    {
        Assert.AreEqual(expected, AgentStatus.Parse(text));
    }

    [TestMethod]
    public void EveryPhase_WrittenThenParsed_RoundTrips()
    {
        foreach (var phase in Enum.GetValues<AgentPhase>())
        {
            Assert.AreEqual(phase, AgentStatus.Parse(AgentStatus.Write(phase)));
        }
    }

    [TestMethod]
    public void WordSurroundedByWhitespace_Parsed_IsTrimmed()
    {
        Assert.AreEqual(AgentPhase.Watching, AgentStatus.Parse("  Watching\r\n"));
    }

    [TestMethod]
    [DataRow("Hacked")]
    [DataRow("watching")]
    [DataRow("3")]
    [DataRow("-1")]
    [DataRow("")]
    [DataRow(null)]
    public void UnknownWordNumberOrNothing_Parsed_IsUnknown(string? text)
    {
        Assert.AreEqual(AgentPhase.Unknown, AgentStatus.Parse(text));
    }

    [TestMethod]
    public void TextLongerThanLimit_Parsed_IsUnknown()
    {
        // Enum.TryParse would accept this list, so only the length check refuses it.
        var text = string.Join(",", Enumerable.Repeat("Watching", 9));

        Assert.AreEqual(AgentPhase.Unknown, AgentStatus.Parse(text));
    }

    [TestMethod]
    public void CommaSeparatedWords_Parsed_IsUnknown()
    {
        Assert.AreEqual(AgentPhase.Unknown, AgentStatus.Parse("Starting,Watching"));
    }

    [TestMethod]
    public void WatchingPhase_Described_TellsUserToPressDone()
    {
        Assert.Contains("Done", AgentStatus.Describe(AgentPhase.Watching));
    }
}
