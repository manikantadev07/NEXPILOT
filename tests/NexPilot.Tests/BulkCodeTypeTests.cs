using System.Text;
using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class BulkCodeTypeTests
{
    [Fact]
    public void ValidateProposal_Allows5000LineCodeBlockAndRejectsOverLimit()
    {
        var sb = new StringBuilder();
        for (int i = 1; i <= 5000; i++)
            sb.AppendLine($"public int ComputeValue_{i:D4}(int x) => x + {i};");
        var code5k = sb.ToString();
        Assert.True(code5k.Length > 200_000);
        Assert.True(code5k.Length <= CommandParser.MaxTypeChars);

        var ok = ActionDispatcher.ValidateProposal(new ActionProposal("code-5k", ActionType.TypeText, 1, Text: code5k));
        Assert.Null(ok);

        var over = new string('x', CommandParser.MaxTypeChars + 1);
        Assert.NotNull(ActionDispatcher.ValidateProposal(new ActionProposal("code-over", ActionType.TypeText, 1, Text: over)));
    }

    [Fact]
    public void OfflinePolicy_CanUseCloudNow_IsFalseWhenLocalOnly()
    {
        var s = new NexPilotSettings { LocalOnly = true };
        Assert.False(OfflinePolicy.CanUseCloudNow(s));
    }
}
