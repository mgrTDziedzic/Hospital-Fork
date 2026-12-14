using System.Collections.Generic;
using Verse;
using Verse.AI;

namespace Hospital.AI;

// A visitor waits next to a busy MedPod (target A) at a cell it walks to first (target B).
// The job expires every ~120 ticks with checkOverrideOnExpire; the think tree then runs again and,
// once the pod is free, MedPod's own job giver hands out the real treatment job.
// Nothing is reserved. See Compat/MedPodVisitorPatch.cs.
public class JobDriver_WaitForMedPod : JobDriver
{
    public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

    // Re-issuing the wait job for the same pod must not restart the walk.
    public override bool IsContinuation(Job j) => j.GetTarget(TargetIndex.A) == job.GetTarget(TargetIndex.A);

    public override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedOrNull(TargetIndex.A);
        this.FailOnForbidden(TargetIndex.A);
        yield return Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.OnCell);
        var wait = ToilMaker.MakeToil("WaitForMedPod");
        wait.initAction = () => pawn.pather.StopDead();
        wait.tickIntervalAction = delta =>
        {
            if (pawn.IsHashIntervalTick(60, delta)) pawn.rotationTracker.FaceTarget(job.GetTarget(TargetIndex.A));
        };
        wait.defaultCompleteMode = ToilCompleteMode.Never;
        yield return wait;
    }
}
