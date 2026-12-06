using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.InMemory;

namespace UAI.ZeroVP.Data.DependencyInjection;

/// <summary>
/// Registrace datové vrstvy do kontejneru služeb.
/// API tak nemusí znát konkrétní implementaci úložiště – zná jen <see cref="ITodoRepository"/>.
/// </summary>
public static class DataServiceCollectionExtensions
{
    /// <summary>
    /// Zaregistruje paměťové úložiště úkolů jako singleton.
    /// <para>
    /// Singleton je zde nutnost: data drží samotná instance repozitáře,
    /// takže scoped registrace by znamenala prázdné úložiště pro každý požadavek.
    /// </para>
    /// <para>
    /// <see cref="TodoStorageHostedService"/> initializes the repository on startup (writability check,
    /// loading or seeding <see cref="InMemoryTodoOptions.StorageFilePath"/>); changes are written through.
    /// </para>
    /// </summary>
    /// <param name="services">Kolekce služeb.</param>
    /// <param name="configure">Volitelná úprava nastavení úložiště.</param>
    public static IServiceCollection AddInMemoryTodoData(
        this IServiceCollection services,
        Action<InMemoryTodoOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new InMemoryTodoOptions();
        configure?.Invoke(options);

        services.AddSingleton(options);
        // The application normally registers its own time source; this is only the default.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(sp => new InMemoryTodoRepository(
            sp.GetRequiredService<InMemoryTodoOptions>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<InMemoryTodoRepository>>()));
        services.AddSingleton<ITodoRepository>(sp => sp.GetRequiredService<InMemoryTodoRepository>());
        services.AddHostedService<TodoStorageHostedService>();

        return services;
    }
}
