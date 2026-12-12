using Bing.Swashbuckle.Aggregation;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class DocumentStructureGuardTests
{
    [Theory]
    [InlineData(63, true)]
    [InlineData(64, false)]
    public void Depth_budget_is_checked_before_object_construction(int depth, bool accepted)
    {
        var source = OpenApi[..^1] + ",\"x-value\":" + new string('[', depth) + "0" + new string(']', depth) + "}";
        if (accepted) DocumentStructureGuard.Validate(source, default);
        else Assert.Throws<InvalidDataException>(() => DocumentStructureGuard.Validate(source, default));
    }

    [Theory]
    [InlineData(99_999, true)]
    [InlineData(100_000, false)]
    public void Node_budget_counts_scalar_values_and_the_container(int count, bool accepted)
    {
        var source = "[" + string.Join(',', Enumerable.Repeat("0", count)) + "]";
        if (accepted) DocumentStructureGuard.Validate(source, default);
        else Assert.Throws<InvalidDataException>(() => DocumentStructureGuard.Validate(source, default));
    }

    [Theory]
    [InlineData("x: &a [*a]")]
    [InlineData("x: *missing")]
    [InlineData("x: &a 1\ny: &a 2")]
    [InlineData("---\nx: 1\n---\ny: 2")]
    public void Recursive_unknown_duplicate_anchors_and_multiple_documents_are_rejected(string source)
        => Assert.Throws<InvalidDataException>(() => DocumentStructureGuard.Validate(source, default));

    [Fact]
    public void Alias_expansion_counts_reused_nodes_without_expanding_the_object_graph()
    {
        var source = "x: &a [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]\n";
        foreach (var pair in new[] { ("b", "a"), ("c", "b"), ("d", "c"), ("e", "d"), ("f", "e") })
            source += pair.Item1 + ": &" + pair.Item1 + " [" + string.Join(",", Enumerable.Repeat("*" + pair.Item2, 10)) + "]\n";
        Assert.Throws<InvalidDataException>(() => DocumentStructureGuard.Validate(source, default));
    }

    [Fact]
    public async Task Bounded_yaml_aliases_are_preserved_through_the_real_aggregator()
    {
        const string source = "openapi: 3.0.1\ninfo: {title: test, version: '1'}\npaths: {}\nx-source: &values [1, 2]\nx-copy: *values\n";
        using var aggregator = Create(new RecordingHandler(() => Response(source)));
        Assert.Equal(source, System.Text.Encoding.UTF8.GetString((await aggregator.GetDocumentAsync("orders")).GetContent()));
    }

    [Fact]
    public void Cancellation_is_observed_before_reading_structure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => DocumentStructureGuard.Validate(OpenApi, cancellation.Token));
    }
}
