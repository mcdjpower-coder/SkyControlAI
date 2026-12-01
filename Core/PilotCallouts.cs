namespace SkyControl;

public sealed class PilotCallouts
{
    private bool takeoffRoll, positiveRate, v1Called, rotateCalled;

    public IEnumerable<string> Observe(AircraftPosition? aircraft, FlightStage stage, int v1, int rotate)
    {
        if (aircraft?.Motion is not { } motion)
        {
            takeoffRoll = positiveRate = v1Called = rotateCalled = false;
            yield break;
        }

        if (motion.OnGround)
        {
            if (motion.GroundSpeedKt < 10 || stage == FlightStage.Arrived)
            {
                takeoffRoll = positiveRate = v1Called = rotateCalled = false;
                yield break;
            }
            if (stage != FlightStage.GroundRoll || motion.GroundSpeedKt < 45) yield break;
            takeoffRoll = true;
            if (v1 > 0 && !v1Called && motion.IndicatedAirspeedKt >= v1)
            {
                v1Called = true;
                yield return "V one";
            }
            if (rotate > 0 && !rotateCalled && motion.IndicatedAirspeedKt >= rotate)
            {
                rotateCalled = true;
                yield return "Rotate";
            }
            yield break;
        }

        if (takeoffRoll && !positiveRate && motion.HeightAboveGroundFeet is >= 15 and <= 400 &&
            motion.VerticalSpeedFpm >= 300)
        {
            positiveRate = true;
            yield return "Positive rate";
        }
    }
}
