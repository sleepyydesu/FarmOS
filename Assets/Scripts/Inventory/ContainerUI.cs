// Scripts/Inventory/ContainerUI.cs
//
// The window you get when you press F on a chest or a vault.
//
// IMGUI, like PartMenuUI — a deliberate placeholder that matches what the rest
// of the block menus already look like, rather than a half-integration into
// InventoryUI's procedural uGUI panel (which is built around the player's own
// forty slots and would need real surgery to host a second container).
//
// It draws from a SERVER SNAPSHOT, not from the container object. On a client
// the chest's slots are empty — contents never replicate by default — so
// anything that reads the block directly works on the host and shows an empty
// chest to everyone else, which is exactly the kind of bug that only turns up
// when a second person joins.
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

public class ContainerUI : MonoBehaviour
{
    public static ContainerUI Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance.target != null;

    private NetworkObject target;
    private string title = "Container";
    private int slotCount;
    private readonly List<int> indices = new();
    private readonly List<ItemStack> stacks = new();

    private Vector2 scroll;
    private int openedFrame;

    private void Awake() => Instance = this;

    public void Open(Component containerBlock)
    {
        if (containerBlock == null) return;

        var nob = containerBlock.GetComponent<NetworkObject>()
               ?? containerBlock.GetComponentInParent<NetworkObject>();
        if (nob == null) return;

        target = nob;
        title = StorageManager.ContainerNameOf(nob);
        openedFrame = Time.frameCount;
        slotCount = 0;
        indices.Clear();
        stacks.Clear();

        StorageManager.Instance?.RequestOpen(containerBlock);
    }

    public void Close()
    {
        if (target == null) return;
        target = null;
        StorageManager.Instance?.RequestClose();
    }

    /// <summary>Applies a server snapshot. Ignores one for a container we are not looking at.</summary>
    public void ApplySnapshot(NetworkObject nob, int count, int[] slotIndices,
                              NetworkItemStack[] netStacks)
    {
        if (nob == null || nob != target) return;

        slotCount = count;
        indices.Clear();
        stacks.Clear();

        if (slotIndices == null || netStacks == null) return;

        for (int i = 0; i < slotIndices.Length && i < netStacks.Length; i++)
        {
            ItemStack s = netStacks[i].ToItemStack();
            if (s == null || s.item == null) continue;
            indices.Add(slotIndices[i]);
            stacks.Add(s);
        }
    }

    private void Update()
    {
        if (target == null) return;

        // Block removed, or we walked away.
        if (target == null || DistanceToTarget() > 8f) { Close(); return; }

        bool interact = InputManager.Instance != null && InputManager.Instance.InteractPressed;
        bool escape = UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame == true;
        if (Time.frameCount != openedFrame && (interact || escape)) Close();
    }

    private float DistanceToTarget()
    {
        Camera cam = Camera.main;
        if (cam == null || target == null) return 0f;
        return Vector3.Distance(target.transform.position, cam.transform.position);
    }

    // ── Window ────────────────────────────────────────────────────────────────

    private void OnGUI()
    {
        if (target == null) return;

        const int w = 460, h = 400;
        Rect rect = new((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
        GUI.Box(rect, GUIContent.none);

        GUILayout.BeginArea(new Rect(rect.x + 12, rect.y + 10, w - 24, h - 20));

        var rich = new GUIStyle(GUI.skin.label) { richText = true };
        GUILayout.Label($"<b>{title}</b>", rich);

        int used = stacks.Count;
        GUILayout.Label($"{used} / {slotCount} slots used   —   {TotalItems()} items");

        DrawAccessModeRow(rich);

        GUILayout.Space(6);
        GUILayout.Label("Click a stack to take it:");

        scroll = GUILayout.BeginScrollView(scroll);

        if (stacks.Count == 0)
        {
            GUILayout.Label("Empty.");
        }
        else
        {
            for (int i = 0; i < stacks.Count; i++)
            {
                ItemStack s = stacks[i];
                string label = $"{s.item.itemName}  x{s.amount}";
                if (GUILayout.Button(label, GUILayout.Height(24)))
                    StorageManager.Instance?.RequestTake(target, indices[i]);
            }
        }

        GUILayout.EndScrollView();

        GUILayout.Space(4);
        if (GUILayout.Button("Deposit backpack", GUILayout.Height(26)))
            StorageManager.Instance?.RequestDepositAll(target);

        if (GUILayout.Button("Close (F)", GUILayout.Height(24))) Close();

        GUILayout.EndArea();
    }

    private void DrawAccessModeRow(GUIStyle rich)
    {
        if (target == null) return;

        ChestAccessBlock.AccessMode current;
        if (target.TryGetComponent(out VaultPortBlock port)) current = port.mode;
        else if (target.TryGetComponent(out ChestAccessBlock chest)) current = chest.mode;
        else return;

        GUILayout.Space(4);
        GUILayout.Label("Pipe access  —  <b>Push</b> is the only mode that SENDS", rich);

        GUILayout.BeginHorizontal();
        foreach (ChestAccessBlock.AccessMode m in
                 System.Enum.GetValues(typeof(ChestAccessBlock.AccessMode)))
        {
            bool isCurrent = current == m;
            GUI.enabled = !isCurrent;
            if (GUILayout.Button(isCurrent ? $"[{m}]" : m.ToString(), GUILayout.Height(22)))
                StorageManager.Instance?.RequestSetAccessMode(target, m);
            GUI.enabled = true;
        }
        GUILayout.EndHorizontal();
    }

    private int TotalItems()
    {
        int total = 0;
        foreach (var s in stacks) total += s.amount;
        return total;
    }
}
