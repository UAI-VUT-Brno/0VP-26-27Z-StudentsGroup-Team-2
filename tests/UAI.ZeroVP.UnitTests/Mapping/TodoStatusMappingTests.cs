using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Abstractions;

namespace UAI.ZeroVP.UnitTests.Mapping;

/// <summary>Tests for mapping the optional <c>isCompleted</c> parameter to <see cref="TodoStatus"/>.</summary>
public sealed class TodoStatusMappingTests
{
    [Fact]
    public void FromIsCompleted_Null_ReturnsNull()
    {
        Assert.Null(TodoStatusMapping.FromIsCompleted(null));
    }

    [Theory]
    [InlineData(true, TodoStatus.Closed)]
    [InlineData(false, TodoStatus.Open)]
    public void FromIsCompleted_BooleanValue_MapsToTodoStatus(bool isCompleted, TodoStatus expected)
    {
        Assert.Equal(expected, TodoStatusMapping.FromIsCompleted(isCompleted));
    }
}
