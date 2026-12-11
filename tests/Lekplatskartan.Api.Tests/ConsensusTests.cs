using Lekplatskartan.Api.Community;

namespace Lekplatskartan.Api.Tests;

public sealed class ConsensusTests
{
    [Theory]
    [InlineData(0, 0, 0, "none", 0)]
    [InlineData(0, 0, 5, "mixed", 0)]
    [InlineData(1, 0, 0, "mixed", 1)]
    [InlineData(0, 1, 0, "mixed", 1)]
    [InlineData(2, 0, 10, "yes", 2)]
    [InlineData(0, 2, 10, "no", 2)]
    [InlineData(7, 3, 5, "yes", 10)]
    [InlineData(3, 7, 5, "no", 10)]
    [InlineData(6, 4, 0, "mixed", 10)]
    [InlineData(4, 6, 0, "mixed", 10)]
    [InlineData(2, 1, 0, "mixed", 3)]
    public void Consensus_retains_vote_counts_and_uses_only_yes_and_no_for_the_threshold(
        int yes, int no, int unknown, string outcome, int answered)
    {
        var result = Consensus.Calculate(yes, no, unknown);

        Assert.Equal(new Consensus(yes, no, unknown, yes + no + unknown, outcome), result);
        Assert.Equal(answered, result.Answered);
    }
}
