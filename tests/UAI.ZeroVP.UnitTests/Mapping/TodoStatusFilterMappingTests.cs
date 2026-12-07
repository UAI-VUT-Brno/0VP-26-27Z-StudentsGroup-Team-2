using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Abstractions;

namespace UAI.ZeroVP.UnitTests.Mapping;

/// <summary>Tests for mapping the optional <c>isCompleted</c> parameter to <see cref="TodoStatusFilter"/>.</summary>
public sealed class TodoStatusFilterMappingTests
{
    [Theory]
    [InlineData(null, TodoStatusFilter.All)]
    [InlineData(true, TodoStatusFilter.Completed)]
    [InlineData(false, TodoStatusFilter.Open)]
    public void FromIsCompleted_MapsEveryValue(bool? isCompleted, TodoStatusFilter expected)
    {
        Assert.Equal(expected, TodoStatusFilterMapping.FromIsCompleted(isCompleted));
    }
}
