using Polly;
using Polly.CircuitBreaker;
using Yarp.ReverseProxy.Forwarder;

namespace Blog.Gateway;

// A circuit breaker per outgoing DelegatingHandler chain, wrapped around
// each cluster's HttpMessageHandler via WrapHandler — YARP's documented
// extensibility point for this. context.ClusterId means blog-api and
// blog-notifications each get their own independent breaker, so a
// struggling backend doesn't trip the other's circuit too. No retry
// here on purpose — see learning-notes/notes/46-resilience-polly.md for
// why retrying at a stateless proxy is riskier than retrying at the
// original caller (blog-blazor's AuthorizedClient already does that).
public class CircuitBreakerForwarderHttpClientFactory : ForwarderHttpClientFactory
{
    protected override HttpMessageHandler WrapHandler(ForwarderHttpClientContext context, HttpMessageHandler handler)
    {
        var innerHandler = base.WrapHandler(context, handler);

        var pipeline = new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions<HttpResponseMessage>
            {
                // What counts as a "failure" for this breaker: a thrown
                // exception (e.g. connection refused), or any 5xx response.
                ShouldHandle = args => ValueTask.FromResult(
                    args.Outcome.Exception is not null ||
                    (args.Outcome.Result is { } response && (int)response.StatusCode >= 500)),
                // Trips the breaker once 50% of calls in the sampling
                // window are failures.
                FailureRatio = 0.5,
                // ...but only once at least 10 calls have happened in that
                // window — otherwise one failed call out of one would
                // already be a 100% failure ratio and trip immediately.
                MinimumThroughput = 10,
                // The rolling window failures are measured over.
                SamplingDuration = TimeSpan.FromSeconds(30),
                // Once tripped, how long the breaker stays open (failing
                // fast, no calls actually attempted) before allowing a
                // trial call through to see if the backend has recovered.
                BreakDuration = TimeSpan.FromSeconds(30)
            })
            .Build();

        return new CircuitBreakerHandler(pipeline) { InnerHandler = innerHandler };
    }

    private class CircuitBreakerHandler(ResiliencePipeline<HttpResponseMessage> pipeline) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => pipeline.ExecuteAsync(
                async ct => await base.SendAsync(request, ct),
                cancellationToken).AsTask();
    }
}
