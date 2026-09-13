// Scripts/Blocks/Pipes/FluidPipeBlock.cs
//
// Vacuum pipe for fluids. Joins other fluid pipes into a network and talks to
// any fluid port or pump it touches.
//
// Deliberately a different block from the item pipe: a fluid line that could
// accidentally feed a chest is a bug you would only find by wondering where your
// diesel went.
using UnityEngine;

public class FluidPipeBlock : PipeBlock
{
    public const string Key = "FluidPipe";

    public override string PipeKey => Key;

    public override bool IsEndpoint(BaseBlock neighbour) =>
        neighbour is IFluidPipeEndpoint;

    private void Reset()
    {
        pipeColor = new Color(0.35f, 0.62f, 0.78f);
        throughput = 300f;
    }
}
