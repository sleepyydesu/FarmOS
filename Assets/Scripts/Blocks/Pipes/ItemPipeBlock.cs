// Scripts/Blocks/Pipes/ItemPipeBlock.cs
//
// Vacuum pipe for items. Joins other item pipes into a network and talks to any
// access chest or vault port it touches.
using UnityEngine;

public class ItemPipeBlock : PipeBlock
{
    public const string Key = "ItemPipe";

    public override string PipeKey => Key;

    public override bool IsEndpoint(BaseBlock neighbour) =>
        neighbour is IItemPipeEndpoint;

    private void Reset()
    {
        pipeColor = new Color(0.78f, 0.62f, 0.32f);
        throughput = 8f;   // items per second — pipes move goods, not floods
    }
}
