namespace Transom.Core.Tests.Http;

/// <summary><see cref="IProgress{T}"/> that records on the reporting thread. <c>Progress&lt;T&gt;</c>
/// delivers through <c>SynchronizationContext.Post</c>, which can land after the awaited call
/// returns, so a test that asserts on what was reported right after it must use this instead.</summary>
internal sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}