// Scripts/Vehicle/ControlBlock.cs
//
// A SWITCH or a BUTTON. Wire it (Connector tool) to an ENGINE and the engine
// only runs while the control is on. Wire it to a DRIVER SEAT as well and it
// shows up in the seat's bar: sitting in the seat, its number key works it.
//
//   Switch  (momentary = false)  each press flips it on or off
//   Button  (momentary = true)   on only while it is held down
//
// Standing next to one, F works it too (hold F on a button).
//
// State lives on the server and is pushed to everyone through VehicleManager,
// like the engine's power level. A switch's state is saved; a button is
// always off when the world loads.
using UnityEngine;

public class ControlBlock : VehiclePart
{
    [Header("Control")]
    [Tooltip("Button: on only while held. Switch: each press flips it.")]
    public bool momentary;

    [Header("Model (found by name under the model if empty)")]
    [Tooltip("Switch lever, turned on its hinge.")]
    public Transform lever;
    [Tooltip("Button cap, pressed in.")]
    public Transform cap;
    [Tooltip("Lights up green when on, dim red when off.")]
    public Renderer lamp;

    public Color onColor = new(0.25f, 1f, 0.35f);
    public Color offColor = new(0.55f, 0.08f, 0.05f);
    [Tooltip("Lever angle either side of upright (degrees).")]
    public float leverAngle = 28f;
    [Tooltip("How far the cap sinks when pressed (m).")]
    public float capTravel = 0.05f;

    /// <summary>Set on every machine by VehicleManager.</summary>
    public bool IsOn { get; private set; }

    public void SetOn(bool on) => IsOn = on;

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) && (other is EngineBlock || other is DriverSeatBlock);

    private Quaternion leverRest;
    private Vector3 capRest;
    private float shown;
    private MaterialPropertyBlock props;
    private bool cached;

    private void Cache()
    {
        cached = true;
        if (lever == null) lever = Find("Lever");
        if (cap == null) cap = Find("Cap");
        if (lamp == null)
        {
            Transform l = Find("Lamp");
            if (l == null) l = cap;
            if (l != null) lamp = l.GetComponent<Renderer>();
        }
        if (lever != null) leverRest = lever.localRotation;
        if (cap != null) capRest = cap.localPosition;
        props = new MaterialPropertyBlock();
        shown = IsOn ? 1f : 0f;
        Draw();
    }

    private Transform Find(string n)
    {
        foreach (Transform t in GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
        return null;
    }

    private void Update()
    {
        if (!cached) Cache();
        float target = IsOn ? 1f : 0f;
        if (Mathf.Approximately(shown, target)) return;
        shown = Mathf.MoveTowards(shown, target, Time.deltaTime * 12f);
        Draw();
    }

    private void Draw()
    {
        if (lever != null) lever.localRotation = leverRest * Quaternion.Euler(Mathf.Lerp(-leverAngle, leverAngle, shown), 0f, 0f);
        if (cap != null) cap.localPosition = capRest + Vector3.down * (capTravel * shown);
        if (lamp != null)
        {
            Color c = Color.Lerp(offColor, onColor, shown);
            lamp.GetPropertyBlock(props);
            props.SetColor("_BaseColor", c);
            props.SetColor("_EmissionColor", c * Mathf.Lerp(0.6f, 3f, shown));
            lamp.SetPropertyBlock(props);
        }
    }
}
