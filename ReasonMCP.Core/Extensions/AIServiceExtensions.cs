using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using OllamaSharp;
using ReasonMCP.Core.Handlers;

namespace ReasonMCP.Core.Extensions
{
    public static class AIServiceExtensions
    {
        public static IHostApplicationBuilder AddReasonOllamaService(
            this IHostApplicationBuilder builder
        )
        {
            builder.Services.AddHttpClient("Alpaca", client =>
            {
                client.BaseAddress = new Uri("http://127.0.0.1:11434");
                client.Timeout = TimeSpan.FromMinutes(5);
            })
            .RemoveAllLoggers()
            .AddHttpMessageHandler<LoggingDelegatingHandler>()
            .AddStandardResilienceHandler(options =>
            {
                options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(5);
                options.AttemptTimeout.Timeout = TimeSpan.FromMinutes(5);
                //  Sample duration must be at least twice the attempt timeout
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(10);
                options.CircuitBreaker.FailureRatio = 0.9;
                options.CircuitBreaker.MinimumThroughput = 10;
                options.Retry.MaxRetryAttempts = 1;
            });

            return builder;
        }

        public static IHostApplicationBuilder AddChatCompletionService(this IHostApplicationBuilder builder)
        {
            // We instantiate OllamaApiClient INLINE, directly returning the IChatCompletionService.
            builder.Services.AddKeyedSingleton<IChatCompletionService>("Reason", (sp, key) =>
            {
                var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("Alpaca");

                // Private instance just for chat
                var ollamaClient = new OllamaApiClient(httpClient) { SelectedModel = "Reason" };

                IChatClient chatClient = new ChatClientBuilder(ollamaClient)
                    //  A small model can get stuck asking for tools: stop it after a few rounds
                    .UseFunctionInvocation(configure: client => client.MaximumIterationsPerRequest = 8)
                    .Use(innerClient => new TextToolCallChatClient(
                        innerClient,
                        sp.GetRequiredService<ILogger<TextToolCallChatClient>>()
                    ))
                    .Build();

                return chatClient.AsChatCompletionService();
            });

            //  Seraph explains review findings and never calls tools
            builder.Services.AddKeyedSingleton<IChatCompletionService>("Seraph", (sp, key) =>
            {
                var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("Alpaca");

                IChatClient chatClient = new OllamaApiClient(httpClient) { SelectedModel = "Seraph" };

                return chatClient.AsChatCompletionService();
            });

            return builder;
        }

        public static IHostApplicationBuilder AddMnemosyneSummaryService(this IHostApplicationBuilder builder)
        {
            builder.Services.AddKeyedSingleton<IChatCompletionService>("MnemosyneService", (sp, key) =>
            {
                var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("Alpaca");

                var ollamaClient = new OllamaApiClient(httpClient) { SelectedModel = "Mnemosyne" };

                IChatClient chatClient = new ChatClientBuilder(ollamaClient)
                    .Build();

                return chatClient.AsChatCompletionService();
            });

            return builder;
        }
    }
}