namespace TenetSat.Tests;

public class StreamingTests
{
    [Theory]
    [InlineData("3 0 1 2 0\n", true)]
    [InlineData("3 0 1 0\n", false)]
    [InlineData("3 1 0 1 0\n3 d 1 0\n4 0 3 2 0\n", true)]
    [InlineData("3 1 0 1 0\n3 d 3 0\n4 0 3 2 0\n", false)]
    [InlineData("3 0 1 3 0\n", false)]
    [InlineData("3 0 1 2 0\n3 0 1 2 0\n", false)]
    [InlineData("2 d 3 0\n3 0 1 2 0\n", true)]
    public void SequentialVerdicts(string proof, bool expected)
    {
        using var d = new TempDir();
        var result = LratChecker.Check(d.File("f", "p cnf 1 2\n1 0\n-1 0\n"),
            d.File("p", Gen.ToBinaryLrat(proof)), new CheckOptions { Threads = 1 });
        Assert.Equal(expected, result.Verified);
        Assert.True(result.Streaming);
    }

    [Fact]
    public void CompareWithBatchChecker()
    {
        using var d = new TempDir();
        var f = d.File("f", "p cnf 1024 6\n1 0\n-1 65 0\n-65 1023 0\n-1023 0\n3 4 0\n-3 4 0\n");
        var rng = new Random(1729);
        for (int i = 0; i < 500; i++)
        {
            string hints = string.Join(" ", Enumerable.Range(0, rng.Next(1,9)).Select(_ => rng.Next(1,10)));
            string proof = "7 65 0 1 2 0\n8 4 0 5 6 0\n8 d " + rng.Next(1,10) + " 0\n9 0 " +
                (i % 3 == 0 ? "7 3 4" : hints) + " 0\n";
            var bytes = Gen.ToBinaryLrat(proof);
            if (i % 7 == 0) Array.Resize(ref bytes, rng.Next(1, bytes.Length));
            string p = d.File("p",bytes);
            bool Check(int threads) => LratChecker.Check(f,p,new CheckOptions {Threads=threads}).Verified;
            Assert.Equal(Check(2), Check(1));
        }
    }

    [Theory]
    [InlineData(511, 1023)]
    [InlineData(512, 1023)]
    [InlineData(10001, 200000)]
    [InlineData(511, 1024)]
    public void BoundaryClauses(int length, int maxVar)
    {
        using var d = new TempDir();
        string clause = string.Join(" ", Enumerable.Range(1, length - 1).Select(v => -v));
        string units = string.Concat(Enumerable.Range(1, length - 1).Select(v => $"{v} 0\n"));
        string cnf = $"p cnf {maxVar} {length + 1}\n{units}{clause} {maxVar} 0\n-{maxVar} 0\n";
        string proof = $"{length + 2} 0 {string.Join(" ", Enumerable.Range(1, length + 1))} 0\n";
        var r = LratChecker.Check(d.File("f", cnf), d.File("p", Gen.ToBinaryLrat(proof)),
            new CheckOptions { Threads = 1 });
        Assert.True(r.Verified, r.Message);
        Assert.True(r.Streaming);
    }

    [Fact]
    public void RejectsEveryTruncationOfFinalStep()
    {
        using var d = new TempDir();
        var f = d.File("f", "p cnf 1 2\n1 0\n-1 0\n");
        byte[] proof = Gen.ToBinaryLrat("4095 0 1 2 0\n");
        for (int i = 0; i < proof.Length; i++)
            Assert.False(LratChecker.Check(f, d.File("p", proof[..i]),
                new CheckOptions { Threads = 1 }).Verified);
    }

    [Fact]
    public void LongLearnedClauseAndWideDeletion()
    {
        using var d = new TempDir();
        var proof = $"2 d 134217729 0\n3 {string.Join(" ", Enumerable.Range(1, 8193))} 0 1 0\n4 0 1 2 0\n";
        var r = LratChecker.Check(d.File("f", "p cnf 8193 2\n1 0\n-1 0\n"),
            d.File("p", Gen.ToBinaryLrat(proof)), new CheckOptions { Threads = 1, BatchBytes = 1 });
        Assert.True(r.Verified && r.Streaming, r.Message);
        Assert.Equal(2, r.Additions);
        Assert.Equal(1, r.Deletions);
    }

    [Fact]
    public void RatAndSparseVariablesRemainInStream()
    {
        using var d = new TempDir();
        string cnf = "p cnf 9000000 4\n-1 3 0\n3 2 0\n9000000 0\n-9000000 0\n";
        var r = LratChecker.Check(d.File("f", cnf),
            d.File("p", Gen.ToBinaryLrat("5 1 2 0 -1 2 0\n6 0 3 4 0\n")),
            new CheckOptions { Threads = 1 });
        Assert.True(r.Verified && r.Streaming, r.Message);
        Assert.Equal(1, r.RatSteps);
    }

    [Fact]
    public void RejectsOverflowAfterConflict()
    {
        using var d = new TempDir();
        var bytes = Gen.ToBinaryLrat("3 0 1 2 0\n");
        byte[] malformed = [..bytes[..^1], ..Enumerable.Repeat((byte)128, 9), 2, 0];
        var r = LratChecker.Check(d.File("f", "p cnf 1 2\n1 0\n-1 0\n"),
            d.File("p", malformed), new CheckOptions { Threads = 1 });
        Assert.False(r.Verified);
    }
}
