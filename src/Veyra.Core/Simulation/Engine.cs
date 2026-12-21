using System;
using System.Collections.Generic;
using System.Threading;
using Veyra.Core.Observations;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;

namespace Veyra.Core.Simulation;

/// <summary>Ground-truth label. Never written into learner-visible records.</summary>
public enum CausalLabel
{
    /// <summary>Ordinary activity.</summary>
    Benign,

    /// <summary>Benign activity designed to resemble malicious activity.</summary>
    BenignSuspicious,

    /// <summary>Adversary activity.</summary>
    Malicious,
}

/// <summary>Why something happened. Propagates from activities to actions to observations.</summary>
internal sealed record CausalContext(
    ActivityId Activity,
    CausalLabel Label,
    string? ScenarioId,
    string? StepId,
    ActionId? ParentAction,
    RandomStreamKey Stream);

/// <summary>Base type for all action requests.</summary>
internal abstract record ActionRequest
{
    /// <summary>Gets the stable action kind, for example <c>windows.logon.network</c>.</summary>
    public abstract string Kind { get; }
}

/// <summary>Encodes how a real system behaves when an action occurs.</summary>
internal interface IActionHandler<in TRequest>
    where TRequest : ActionRequest
{
    void Handle(TRequest request, ActionContext context);
}

/// <summary>Explicit handler registration. No reflection or assembly scanning.</summary>
internal sealed class ActionRegistry
{
    private readonly Dictionary<Type, Action<ActionRequest, ActionContext>> _handlers = [];

    public void Register<TRequest>(IActionHandler<TRequest> handler)
        where TRequest : ActionRequest
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (!_handlers.TryAdd(typeof(TRequest), (request, context) => handler.Handle((TRequest)request, context)))
        {
            throw new InvalidOperationException($"A handler for {typeof(TRequest).Name} is already registered.");
        }
    }

    internal void Dispatch(ActionRequest request, ActionContext context)
    {
        if (!_handlers.TryGetValue(request.GetType(), out Action<ActionRequest, ActionContext>? handler))
        {
            throw new InvalidOperationException($"No handler is registered for action {request.Kind} ({request.GetType().Name}).");
        }

        handler(request, context);
    }
}

/// <summary>An observation with its causal chain.</summary>
internal readonly record struct ObservationEnvelope(
    ObservationId Id,
    SimInstant Time,
    Observation Payload,
    CausalContext Cause,
    ActionId Action,
    string ActionKind);

/// <summary>Receives observations from the engine and advances its write watermark.</summary>
internal interface IObservationSink
{
    void Accept(in ObservationEnvelope observation);

    void Advance(SimInstant now);

    void Complete();
}

/// <summary>Execution context of one action.</summary>
internal sealed class ActionContext
{
    private readonly SimulationEngine _engine;

    internal ActionContext(SimulationEngine engine, SimInstant now, ActionId id, ActionRequest request, CausalContext cause)
    {
        _engine = engine;
        Now = now;
        Id = id;
        Request = request;
        Cause = cause;
        Random = DeterministicRandom.Open(cause.Stream / (long)id.Value);
    }

    public SimInstant Now { get; }

    public ActionId Id { get; }

    public ActionRequest Request { get; }

    public CausalContext Cause { get; }

    public DeterministicRandom Random { get; }

    /// <summary>Emits an observation at <c>Now + delay</c>; the delay must not exceed two seconds.</summary>
    public void Emit(Observation observation, TimeSpan delay = default)
    {
        if (delay < TimeSpan.Zero || delay > TimeSpan.FromSeconds(2))
        {
            throw new InvalidOperationException("Inline micro-timelines are limited to two seconds; schedule a separate action instead.");
        }

        _engine.EmitObservation(this, observation, Now + delay);
    }

    /// <summary>Schedules a child action after <paramref name="delay"/>, inheriting causality.</summary>
    public void Schedule(TimeSpan delay, ActionRequest request)
    {
        _engine.ScheduleChild(this, Now + delay, request);
    }
}

/// <summary>Services available to scheduled callbacks (behaviors and scenario steps).</summary>
internal sealed class PlanningContext
{
    private readonly SimulationEngine _engine;

    internal PlanningContext(SimulationEngine engine, SimInstant now)
    {
        _engine = engine;
        Now = now;
    }

    public SimInstant Now { get; }

    public ActivityId NewActivity() => _engine.NewActivity();

    public void Schedule(SimInstant at, ActionRequest request, CausalContext cause) => _engine.ScheduleAction(at, request, cause);

    public void Callback(SimInstant at, Action<PlanningContext> callback) => _engine.ScheduleCallback(at, callback);
}

/// <summary>Deterministic discrete-event engine (simulation engine design section 2).</summary>
internal sealed class SimulationEngine
{
    private readonly Scheduler<Work> _scheduler = new();
    private readonly ActionRegistry _registry;
    private readonly IObservationSink _sink;
    private ulong _nextActivity = 1;
    private ulong _nextAction = 1;
    private ulong _nextObservation = 1;

    public SimulationEngine(ActionRegistry registry, IObservationSink sink)
    {
        _registry = registry;
        _sink = sink;
    }

    public long ProcessedItems { get; private set; }

    public ActivityId NewActivity() => new(_nextActivity++);

    public void ScheduleAction(SimInstant at, ActionRequest request, CausalContext cause)
    {
        _scheduler.Schedule(at, new Work(request, cause, null, null));
    }

    public void ScheduleCallback(SimInstant at, Action<PlanningContext> callback)
    {
        _scheduler.Schedule(at, new Work(null, null, null, callback));
    }

    /// <summary>Runs until the queue holds only work at or after <paramref name="end"/>.</summary>
    public void Run(SimInstant end, CancellationToken cancellation)
    {
        while (_scheduler.TryDequeue(out ScheduleKey key, out Work work))
        {
            if (key.Time >= end)
            {
                break;
            }

            if ((ProcessedItems++ & 0xFFF) == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            _sink.Advance(key.Time);
            if (work.Callback is not null)
            {
                work.Callback(new PlanningContext(this, key.Time));
                continue;
            }

            ActionId id = new(_nextAction++);
            ActionContext context = new(this, key.Time, id, work.Request!, work.Cause!);
            _registry.Dispatch(work.Request!, context);
        }

        _sink.Complete();
    }

    internal void EmitObservation(ActionContext context, Observation observation, SimInstant at)
    {
        ObservationEnvelope envelope = new(new ObservationId(_nextObservation++), at, observation, context.Cause, context.Id, context.Request.Kind);
        _sink.Accept(envelope);
    }

    internal void ScheduleChild(ActionContext parent, SimInstant at, ActionRequest request)
    {
        CausalContext child = parent.Cause with { ParentAction = parent.Id };
        _scheduler.Schedule(at, new Work(request, child, null, null));
    }

    private readonly record struct Work(ActionRequest? Request, CausalContext? Cause, object? Reserved, Action<PlanningContext>? Callback);
}
