namespace SkyControl;

/// <summary>Warnt an zwei Höhen im Anflug vor gemessener hoher Sinkrate.</summary>
public sealed class ApproachMonitor
{
    public const double SinkWarningFpm = 1000;
    private double? previousHeight;
    private bool sinkWarned, gateCalled;

    public void Reset()
    {
        previousHeight = null;
        sinkWarned = gateCalled = false;
    }

    public IEnumerable<string> Observe(AircraftPosition? aircraft, FlightStage stage)
    {
        if (aircraft?.Motion is not { OnGround: false, HeightAboveGroundFeet: { } height } motion || stage != FlightStage.Arrival)
        {
            Reset();
            yield break;
        }
        if (height > 1500)
        {
            // Durchstart oder Anflug beginnt neu: Rufe wieder scharf schalten.
            sinkWarned = gateCalled = false;
            previousHeight = height;
            yield break;
        }
        bool highSink = motion.VerticalSpeedFpm is { } sink && double.IsFinite(sink) && sink <= -SinkWarningFpm;
        if (previousHeight is { } before)
        {
            if (!gateCalled && before > 450 && height <= 450 && highSink)
            {
                gateCalled = sinkWarned = true;
                yield return "High sink rate. Check approach.";
            }
            else if (!sinkWarned && before > 1000 && height <= 1000 && highSink)
            {
                sinkWarned = true;
                yield return "Sink rate.";
            }
        }
        previousHeight = height;
    }
}
