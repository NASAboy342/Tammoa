using Tammoa.Models;

namespace Tammoa.Services;

/// <summary>Starts the Schedule triggers of enabled flows when their time comes. Runs only while the app is open; missed times are not repeated.</summary>
public interface ISchedulerService
{
    /// <summary>Starts the background timer (every few seconds it calls <see cref="Tick"/>).</summary>
    void Start();

    void Stop();

    /// <summary>Starts every schedule that is due now. Public so tests (and the timer) can drive it.</summary>
    void Tick();

    /// <summary>Every Schedule trigger of every flow, with its next run time.</summary>
    IReadOnlyList<ScheduleInfo> List();
}
