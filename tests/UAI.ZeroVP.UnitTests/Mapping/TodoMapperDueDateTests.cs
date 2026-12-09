using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO.Enums;
using UAI.ZeroVP.DTO.Requests;

namespace UAI.ZeroVP.UnitTests.Mapping;

/// <summary>
/// Tests for the optional <c>DueAtUtc</c> on <see cref="CreateTodoItemRequest"/> (POST) and
/// <see cref="UpdateTodoItemRequest"/> (PUT): mapping in <see cref="TodoMapper.ToEntity"/> and
/// <see cref="TodoMapper.ApplyTo"/>, conversion to UTC, and clearing with <c>null</c>.
/// </summary>
public sealed class TodoMapperDueDateTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 12, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DueUtc = new(2026, 1, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DuePrague = new(2026, 1, 20, 10, 0, 0, TimeSpan.FromHours(1));

    private static TodoItem CreateEntity(DateTimeOffset? dueAtUtc) => new()
    {
        Id = Guid.NewGuid(),
        Title = "Úkol",
        Priority = TodoPriority.Normal,
        CreatedAtUtc = Now,
        DueAtUtc = dueAtUtc,
        UserId = "jan.novak",
        UpdatedAtUtc = Now
    };

    // --- ToEntity (POST) --------------------------------------------------------

    [Fact]
    public void ToEntity_WithDueAtUtc_SetsDueDate()
    {
        var request = new CreateTodoItemRequest { Title = "Úkol", DueAtUtc = DueUtc, UserId = "jan.novak" };

        var entity = request.ToEntity(Now);

        Assert.Equal(DueUtc, entity.DueAtUtc);
    }

    [Fact]
    public void ToEntity_WithOffset_StoresSameInstantInUtc()
    {
        var request = new CreateTodoItemRequest { Title = "Úkol", DueAtUtc = DuePrague, UserId = "jan.novak" };

        var entity = request.ToEntity(Now);

        var due = Assert.NotNull(entity.DueAtUtc);
        Assert.Equal(TimeSpan.Zero, due.Offset);
        Assert.Equal(DueUtc.UtcDateTime, due.UtcDateTime);
    }

    [Fact]
    public void ToEntity_WithoutDueAtUtc_LeavesDueDateEmpty()
    {
        var entity = new CreateTodoItemRequest { Title = "Úkol", UserId = "jan.novak" }.ToEntity(Now);

        Assert.Null(entity.DueAtUtc);
    }

    // --- ApplyTo (PUT) ----------------------------------------------------------

    [Fact]
    public void ApplyTo_WithDueAtUtc_ReplacesExistingDueDate()
    {
        var entity = CreateEntity(dueAtUtc: Now.AddDays(1));
        var request = new UpdateTodoItemRequest { Title = "Úkol", DueAtUtc = DueUtc, UserId = "jan.novak" };

        var updated = request.ApplyTo(entity, Now);

        Assert.Equal(DueUtc, updated.DueAtUtc);
    }

    [Fact]
    public void ApplyTo_WithOffset_StoresSameInstantInUtc()
    {
        var entity = CreateEntity(dueAtUtc: null);
        var request = new UpdateTodoItemRequest { Title = "Úkol", DueAtUtc = DuePrague, UserId = "jan.novak" };

        var updated = request.ApplyTo(entity, Now);

        var due = Assert.NotNull(updated.DueAtUtc);
        Assert.Equal(TimeSpan.Zero, due.Offset);
        Assert.Equal(DueUtc.UtcDateTime, due.UtcDateTime);
    }

    [Fact]
    public void ApplyTo_WithNullDueAtUtc_ClearsExistingDueDate()
    {
        var entity = CreateEntity(dueAtUtc: DueUtc);
        var request = new UpdateTodoItemRequest { Title = "Úkol", DueAtUtc = null, UserId = "jan.novak" };

        var updated = request.ApplyTo(entity, Now);

        Assert.Null(updated.DueAtUtc);
    }

    [Theory]
    [InlineData("""{"title":"Úkol","userId":"jan.novak","dueAtUtc":null}""")]
    [InlineData("""{"title":"Úkol","userId":"jan.novak"}""")]
    public void ApplyTo_JsonBodyWithNullOrMissingDueAtUtc_ClearsExistingDueDate(string json)
    {
        var entity = CreateEntity(dueAtUtc: DueUtc);
        var request = JsonSerializer.Deserialize<UpdateTodoItemRequest>(json, JsonSerializerOptions.Web);
        Assert.NotNull(request);

        var updated = request.ApplyTo(entity, Now);

        Assert.Null(updated.DueAtUtc);
    }

    // --- Validation -------------------------------------------------------------

    [Fact]
    public void Requests_WithDueAtUtc_PassDataAnnotationsValidation()
    {
        var create = new CreateTodoItemRequest { Title = "Úkol", DueAtUtc = DuePrague, UserId = "jan.novak" };
        var update = new UpdateTodoItemRequest { Title = "Úkol", DueAtUtc = DuePrague, UserId = "jan.novak" };

        Assert.True(Validator.TryValidateObject(create, new ValidationContext(create), null, validateAllProperties: true));
        Assert.True(Validator.TryValidateObject(update, new ValidationContext(update), null, validateAllProperties: true));
    }
}
