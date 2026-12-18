using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ReasonMCP.Agents.Agents;
using ReasonMCP.Agents.Strategies;
using ReasonMCP.Agents.Tools;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;
using ReasonMCP.Core.Services;
using ReasonMCP.Skills.Tools;

namespace ReasonMCP.Agents.Extensions
{
    public static class AgentExtensions
    {
        public static IHostApplicationBuilder AddAgentChatStrategies(
            this IHostApplicationBuilder builder
        )
        {
            builder.Services.Configure<ChatSettings>(builder.Configuration.GetSection("ChatSettings"));
            builder.Services.AddScoped<IChatStrategy, BellaAgentStrategy>();
            builder.Services.AddScoped<IChatStrategy, DozerAgentStrategy>();
            builder.Services.AddScoped<IChatStrategy, MozzieAgentStrategy>();
            builder.Services.AddScoped<IChatStrategy, ReasonAgentStrategy>();
            builder.Services.AddScoped<IChatStrategy, SeraphAgentStrategy>();
            builder.Services.AddScoped<IChatStrategy, TankAgentStrategy>();

            return builder;
        }

        public static IHostApplicationBuilder AddAgents(
            this IHostApplicationBuilder builder
        )
        {
            builder.Services.AddScoped<TrinityAgent>();
            builder.Services.AddScoped<BellaAgent>();
            builder.Services.AddScoped<DozerAgent>();
            builder.Services.AddScoped<GladosAgent>();
            builder.Services.AddScoped<MozzieAgent>();
            builder.Services.AddScoped<ReasonAgent>();
            builder.Services.AddScoped<SeraphAgent>();
            builder.Services.AddScoped<TankAgent>();

            return builder;
        }

        public static IHostApplicationBuilder AddAgentServices(
            this IHostApplicationBuilder builder
        )
        {
            builder.Services.AddScoped<ChatHistoryService>();
            builder.Services.AddScoped<CurrentChatContextSummarizer>();
            builder.Services.AddSingleton<IAgentProfileService, AgentProfileService>();
            builder.Services.AddScoped<IGladosAgent, GladosAgent>();
            builder.Services.AddScoped<IMnemosyneAgent, MnemosyneAgent>();

            return builder;
        }

        public static IHostApplicationBuilder AddAIPluginsAndTools(
            this IHostApplicationBuilder builder)
        {
            builder.Services.AddScoped<CodebaseContextSearchTool>();
            builder.Services.AddScoped<DocumentContextSearchTool>();
            builder.Services.AddScoped<MicrosoftSkillsTools>();
            builder.Services.AddScoped<RandomNumberTools>();
            builder.Services.AddScoped<ReadTestResultsTool>();
            builder.Services.AddScoped<ReferenceContextSearchTool>();
            builder.Services.AddScoped<RunUnitTestsTool>();

            //  One for the whole server, so only one test run happens at a time
            builder.Services.AddSingleton<ITestRunnerService, DotnetTestRunnerService>();

            //  Builds an isolated, per-request Kernel holding only the tools an agent's YAML allows
            builder.Services.AddScoped<AgentToolRegistry>();

            return builder;
        }

        public static IHostApplicationBuilder AddSecurityServices(
            this IHostApplicationBuilder builder
        )
        {
            builder.Services.AddSingleton<IFileSystemSecurityService, FileSystemSecurityService>();
            builder.Services.AddSingleton<ILocalFileSystemService, LocalFileSystemService>();

            return builder;
        }
    }
}