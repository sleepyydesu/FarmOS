// Scripts/Network/WorldSync.cs
//
// Replicates the world seed + difficulty from the server to joining clients.
// Without this, every joiner's WorldGenerator picked its own random seed and
// generated a COMPLETELY DIFFERENT world than the host's.
//
// Lives on a scene GameObject (with NetworkObject) in GameWorld. The server's
// WorldGenerator publishes its resolved seed here; client WorldGenerators wait
// for it before generating.
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public class WorldSync : NetworkBehaviour
{
    public static WorldSync Instance { get; private set; }

    private readonly SyncVar<int> seed = new SyncVar<int>();
    private readonly SyncVar<int> difficulty = new SyncVar<int>();

    /// <summary>0 until the server has published the real seed.</summary>
    public int Seed => seed.Value;
    public Difficulty WorldDifficulty => (Difficulty)difficulty.Value;

    private void Awake() => Instance = this;

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    [Server]
    public void ServerSetWorld(int worldSeed, Difficulty worldDifficulty)
    {
        seed.Value = worldSeed;
        difficulty.Value = (int)worldDifficulty;
    }
}
