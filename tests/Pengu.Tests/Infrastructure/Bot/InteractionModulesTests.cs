using Discord.Interactions;
using Discord.WebSocket;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Tests the interaction modules of the application
/// </summary>
public class InteractionModulesTests
{
    #region Methods

    /// <summary>
    /// All modules can be built with the services of the application and provide the expected commands
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ModulesProvideCommands()
    {
        await using (var factory = new WebApplicationFactory<Program>())
        {
            var interactions = factory.Services.GetRequiredService<InteractionService>();

            await interactions.AddModulesAsync(typeof(BotService).Assembly, factory.Services);

            Assert.Equal(["ping"], interactions.SlashCommands.Select(command => command.Name));
        }
    }

    #endregion // Methods
}