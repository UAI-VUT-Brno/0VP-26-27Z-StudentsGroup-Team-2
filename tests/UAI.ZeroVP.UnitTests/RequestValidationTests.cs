using System.ComponentModel.DataAnnotations;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.UnitTests;

/// <summary>
/// DataAnnotations validation tests for request DTOs.
/// </summary>
public sealed class RequestValidationTests
{
    private static bool TryValidate(object instance, out List<ValidationResult> results)
    {
        results = [];
        return Validator.TryValidateObject(
            instance,
            new ValidationContext(instance),
            results,
            validateAllProperties: true);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1440, true)]
    [InlineData(1441, false)]
    public void CreateTodoItemRequest_EstimatedMinutes_ValidatesRange(int? estimatedMinutes, bool expectedValid)
    {
        var request = new CreateTodoItemRequest
        {
            Title = "Valid title",
            EstimatedMinutes = estimatedMinutes
        };

        var isValid = TryValidate(request, out var results);

        Assert.Equal(expectedValid, isValid);
        if (!expectedValid)
        {
            Assert.Contains(results, r => r.MemberNames.Contains(nameof(CreateTodoItemRequest.EstimatedMinutes)));
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1440, true)]
    [InlineData(1441, false)]
    public void UpdateTodoItemRequest_EstimatedMinutes_ValidatesRange(int? estimatedMinutes, bool expectedValid)
    {
        var request = new UpdateTodoItemRequest
        {
            Title = "Valid title",
            EstimatedMinutes = estimatedMinutes
        };

        var isValid = TryValidate(request, out var results);

        Assert.Equal(expectedValid, isValid);
        if (!expectedValid)
        {
            Assert.Contains(results, r => r.MemberNames.Contains(nameof(UpdateTodoItemRequest.EstimatedMinutes)));
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1440, true)]
    [InlineData(1441, false)]
    public void RepeatTodoItemRequest_EstimatedMinutes_ValidatesRange(int? estimatedMinutes, bool expectedValid)
    {
        var request = new RepeatTodoItemRequest
        {
            Title = "Valid title",
            FirstDueAtUtc = new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.Zero),
            RepeatCount = 1,
            EstimatedMinutes = estimatedMinutes
        };

        var isValid = TryValidate(request, out var results);

        Assert.Equal(expectedValid, isValid);
        if (!expectedValid)
        {
            Assert.Contains(results, r => r.MemberNames.Contains(nameof(RepeatTodoItemRequest.EstimatedMinutes)));
        }
    }
}
