// Scripts/Fluids/IFluidPipeEndpoint.cs
//
// Something a fluid pipe network is willing to talk to. Implemented by the tank
// PORT and by the pump — never by a plain tank wall, which is what makes fitting
// a port a real decision rather than a formality.
public interface IFluidPipeEndpoint
{
    /// <summary>What actually holds the fluid, or null when this endpoint is not usable.</summary>
    IFluidContainer FluidEndpoint { get; }

    bool PipeCanGive { get; }
    bool PipeCanTake { get; }

    /// <summary>Units per second this endpoint will move. The network takes the lower of the two.</summary>
    float PipeThroughput { get; }
}
