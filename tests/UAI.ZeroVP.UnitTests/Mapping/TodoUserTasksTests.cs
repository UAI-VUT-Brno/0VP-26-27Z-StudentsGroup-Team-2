using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UAI.ZeroVP.API.Controllers;
using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.DTO.Requests;
using UAI.ZeroVP.DTO.Responses;

namespace UAI.ZeroVP.UnitTests.Mapping;

/// <summary>
/// Testy identifikace uživatele u úkolů (<c>UserId</c>) a filtru „Moje úkoly“:
/// mapování a ořezávání v <see cref="TodoMapper"/>, validace DTO,
/// filtrování v <see cref="InMemoryTodoRepository"/> a předání parametru kontrolerem.
/// </summary>
public sealed class TodoUserTasksTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);

    private static TodoItem CreateItem(string userId = "jan.novak", bool isCompleted = false) => new()
    {
        Id = Guid.NewGuid(),
        Title = "Úkol",
        IsCompleted = isCompleted,
        UserId = userId,
        CreatedAtUtc = Now,
        UpdatedAtUtc = Now
    };

    // --- Mapování -----------------------------------------------------------------

    [Theory]
    [InlineData("jan.novak", "jan.novak")]
    [InlineData("  jan.novak  ", "jan.novak")]
    public void CreateRequest_ToEntity_TrimsUserId(string input, string expected)
    {
        var entity = new CreateTodoItemRequest { Title = "Úkol", UserId = input }.ToEntity(Now);

        Assert.Equal(expected, entity.UserId);
    }

    [Fact]
    public void RepeatRequest_ToEntities_AssignsTrimmedUserIdToAllOccurrences()
    {
        var request = new RepeatTodoItemRequest
        {
            Title = "Týdenní report",
            FirstDueAtUtc = Now,
            RepeatCount = 3,
            UserId = " jan.novak "
        };

        var entities = request.ToEntities(Now);

        Assert.Equal(4, entities.Count);
        Assert.All(entities, e => Assert.Equal("jan.novak", e.UserId));
    }

    [Fact]
    public void RepeatRequest_WithoutUserId_FailsValidation()
    {
        var request = new RepeatTodoItemRequest { Title = "Report", FirstDueAtUtc = Now, RepeatCount = 1 };
        var results = new List<ValidationResult>();

        var isValid = Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);

        Assert.False(isValid);
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(RepeatTodoItemRequest.UserId)));
    }

    [Theory]
    [InlineData(" petr ", "petr")]
    [InlineData("jan.novak", "jan.novak")]
    public void UpdateRequest_ApplyTo_OverwritesUserId(string input, string expected)
    {
        var entity = CreateItem(userId: "puvodni");

        new UpdateTodoItemRequest { Title = "Úkol", UserId = input }.ApplyTo(entity, Now);

        Assert.Equal(expected, entity.UserId);
    }

    [Fact]
    public void Clone_CopiesUserId()
    {
        Assert.Equal("jan.novak", CreateItem(userId: "jan.novak").Clone().UserId);
    }

    [Fact]
    public void ToDto_MapsUserId()
    {
        Assert.Equal("jan.novak", CreateItem("jan.novak").ToDto().UserId);
    }

    // --- Validace DTO -------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Requests_MissingOrBlankUserId_FailValidation(string userId)
    {
        object[] requests =
        [
            new CreateTodoItemRequest { Title = "Úkol", UserId = userId },
            new UpdateTodoItemRequest { Title = "Úkol", UserId = userId },
            new RepeatTodoItemRequest { Title = "Úkol", FirstDueAtUtc = Now, RepeatCount = 1, UserId = userId }
        ];

        foreach (var request in requests)
        {
            var results = new List<ValidationResult>();
            var isValid = Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);

            Assert.False(isValid);
            Assert.Contains(results, r => r.MemberNames.Contains("UserId"));
        }
    }

    [Theory]
    [InlineData("""{"title":"Úkol"}""")]
    [InlineData("""{"title":"Úkol","userId":null}""")]
    public void JsonDeserializedRequests_WithoutUserId_FailValidation(string json)
    {
        var create = JsonSerializer.Deserialize<CreateTodoItemRequest>(json, JsonSerializerOptions.Web);
        var update = JsonSerializer.Deserialize<UpdateTodoItemRequest>(json, JsonSerializerOptions.Web);

        Assert.NotNull(create);
        Assert.NotNull(update);

        var createResults = new List<ValidationResult>();
        var updateResults = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(create, new ValidationContext(create), createResults, validateAllProperties: true));
        Assert.False(Validator.TryValidateObject(update, new ValidationContext(update), updateResults, validateAllProperties: true));
        Assert.Contains(createResults, r => r.MemberNames.Contains(nameof(CreateTodoItemRequest.UserId)));
        Assert.Contains(updateResults, r => r.MemberNames.Contains(nameof(UpdateTodoItemRequest.UserId)));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void Requests_ValidateUserIdMaxLength(int length, bool expectedValid)
    {
        var userId = new string('u', length);
        object[] requests =
        [
            new CreateTodoItemRequest { Title = "Úkol", UserId = userId },
            new UpdateTodoItemRequest { Title = "Úkol", UserId = userId },
            new RepeatTodoItemRequest { Title = "Úkol", FirstDueAtUtc = Now, RepeatCount = 1, UserId = userId }
        ];

        foreach (var request in requests)
        {
            var isValid = Validator.TryValidateObject(request, new ValidationContext(request), null, validateAllProperties: true);
            Assert.Equal(expectedValid, isValid);
        }
    }

    // --- Repozitář ----------------------------------------------------------------

    private static async Task<InMemoryTodoRepository> CreateRepositoryAsync()
    {
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            NullLogger<InMemoryTodoRepository>.Instance);
        await repository.AddAsync(CreateItem("alice"));
        await repository.AddAsync(CreateItem("alice", isCompleted: true));
        await repository.AddAsync(CreateItem("bob"));
        await repository.AddAsync(CreateItem("team"));
        return repository;
    }

    [Theory]
    [InlineData("alice", 2)]
    [InlineData("bob", 1)]
    [InlineData("nikdo", 0)]
    public async Task GetByUserIdAsync_FiltersByUserId(string userId, int expectedCount)
    {
        var repository = await CreateRepositoryAsync();

        var items = await repository.GetByUserIdAsync(userId, TodoStatusFilter.All);

        Assert.Equal(expectedCount, items.Count);
        Assert.All(items, i => Assert.Equal(userId, i.UserId));
    }

    [Theory]
    [InlineData(TodoStatusFilter.Completed, true)]
    [InlineData(TodoStatusFilter.Open, false)]
    public async Task GetByUserIdAsync_CombinesUserIdAndStatusFilter(TodoStatusFilter status, bool expectedIsCompleted)
    {
        var repository = await CreateRepositoryAsync();

        var item = Assert.Single(await repository.GetByUserIdAsync("alice", status));

        Assert.Equal(expectedIsCompleted, item.IsCompleted);
    }

    // --- Kontroler ----------------------------------------------------------------

    [Theory]
    [InlineData("alice")]
    [InlineData("  alice ")]
    public async Task Controller_GetAll_PassesTrimmedUserIdToRepository_AndReturnsFilteredDtos(string userId)
    {
        var items = new[] { CreateItem("alice"), CreateItem("alice") };
        var repository = new Mock<ITodoRepository>(MockBehavior.Strict);
        repository
            .Setup(r => r.GetByUserIdAsync("alice", TodoStatusFilter.Open, It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);
        var controller = new TodosController(repository.Object, TimeProvider.System, NullLogger<TodosController>.Instance);

        var result = await controller.GetAll(false, userId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dtos = Assert.IsAssignableFrom<IReadOnlyList<TodoItemDto>>(ok.Value);
        Assert.Equal(items.Select(i => i.Id), dtos.Select(d => d.Id));
        Assert.All(dtos, d => Assert.Equal("alice", d.UserId));
        repository.VerifyAll();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Controller_GetAll_NullOrWhitespaceUserId_ReturnsTasksOfAllUsers(string? userId)
    {
        var items = new[] { CreateItem("alice"), CreateItem("bob") };
        var repository = new Mock<ITodoRepository>(MockBehavior.Strict);
        repository
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);
        var controller = new TodosController(repository.Object, TimeProvider.System, NullLogger<TodosController>.Instance);

        var result = await controller.GetAll(null, userId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dtos = Assert.IsAssignableFrom<IReadOnlyList<TodoItemDto>>(ok.Value);
        Assert.Equal(2, dtos.Count);
        repository.VerifyAll();
    }
}
