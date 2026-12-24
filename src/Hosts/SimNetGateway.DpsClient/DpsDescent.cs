using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.DpsClient;

/// <summary>
/// DD-047 (R-161): the lines of the simulation's drawing arithmetic a client repeats every frame - the canopy's opening, its collapse after landing (a man's and a cargo load's) and a rope's foot - as the client guide states them. The reference vectors
/// <c>docs/clients/descent-vectors-v1.json</c> (generated from HROT's own functions) pin them; a test reproduces every row.
/// </summary>
public static class DpsDescent
{
    /// <summary>How long a canopy takes to fall flat behind him after touching down (s).</summary>
    public const float CollapseSeconds = 1.2f;

    /// <summary>How open the canopy is (0..1), or -1 when there is none out: on a fast rope, with no canopy, at the exit, in free fall or after the anchor was lost. Opening grows from 0.05 over <paramref name="openSeconds"/> (at least 0.2) while Deploying.</summary>
    public static float Opening(D.DescentKind kind, D.DescentPhase phase, D.CanopyKind canopy, double phaseStart, double now, float openSeconds)
    {
        if (kind == D.DescentKind.DescentKindFastRope || canopy == D.CanopyKind.CanopyKindNoCanopy)
        {
            return -1f;
        }

        return phase switch
        {
            D.DescentPhase.DescentPhaseExit or D.DescentPhase.DescentPhaseFreeFalling or D.DescentPhase.DescentPhaseFalling => -1f,
            D.DescentPhase.DescentPhaseDeploying => Math.Clamp((float)(now - phaseStart) / MathF.Max(0.2f, openSeconds), 0.05f, 1f),
            _ => 1f,
        };
    }

    /// <summary>How far the canopy has fallen flat behind him (0 flying, 1 lying on the ground): over <see cref="CollapseSeconds"/> of the Landing phase, then 1 while Landed.</summary>
    public static float Collapse(D.DescentPhase phase, double phaseStart, double now) => phase switch
    {
        D.DescentPhase.DescentPhaseLanding => Math.Clamp((float)(now - phaseStart) / CollapseSeconds, 0f, 1f),
        D.DescentPhase.DescentPhaseLanded => 1f,
        _ => 0f,
    };

    /// <summary>DD-049: how far a landed cargo load's canopies have fallen (0 flying, 1 lying): over <see cref="CollapseSeconds"/> from the touchdown (the Landed phase), 0 in every other phase.</summary>
    public static float CargoCollapse(D.DescentPhase phase, double phaseStart, double now) =>
        phase == D.DescentPhase.DescentPhaseLanded ? Math.Clamp((float)(now - phaseStart) / CollapseSeconds, 0f, 1f) : 0f;

    /// <summary>A rope hanging from height <paramref name="topZ"/> over the surface at <paramref name="surfaceZ"/>: the height of its foot, and the spare length coiled there (0 when it hangs free).</summary>
    public static (float BottomZ, float Spare) Rope(float topZ, float surfaceZ, float length)
    {
        float drop = topZ - surfaceZ;
        if (drop <= 0f)
        {
            return (topZ, length);
        }

        return drop <= length ? (surfaceZ, length - drop) : (topZ - length, 0f);
    }
}
