using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace Blog.Gateway.Setup;

// Makes the request's trace ID visible in every log line —
// System.Diagnostics.Activity already propagates this automatically to
// Blog.API/blog-notifications on the way out (HttpClient's built-in
// DiagnosticsHandler adds the W3C traceparent header, and YARP forwards
// headers through untouched); this just surfaces it here too. Named
// "TraceId", not "RequestId" (which RemoveExtraPropertiesEnricher
// strips) — RequestId doesn't propagate across services; TraceId, the
// W3C Trace Context id, does
// (learning-notes/notes/49-distributed-tracing-correlation-ids.md).
internal class TraceIdEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var traceId = Activity.Current?.TraceId.ToString();
        if (!string.IsNullOrEmpty(traceId))
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("TraceId", traceId));
        }
    }
}
