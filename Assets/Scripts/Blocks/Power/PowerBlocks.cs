// Scripts/Blocks/Power/PowerBlocks.cs
//
// What the power blocks have in common: they can be wired to anything else on
// the power network, and their moving parts and lamps follow the state
// PowerManager mirrors to every player.
//
// Models: Resources/FarmArt/<name> (Blender, F:\Blender\FarmOS\Power.blend).
// Child names the scripts look for: Rotor (spins), Lamp (lights up), Gauge
// (grows along Y).
using UnityEngine;

public abstract class PowerBlock : VehiclePart, IPowerNode
{
    public PowerLink Power { get; } = new();

    public override bool CanConnectTo(VehiclePart other) => base.CanConnectTo(other) && other is IPowerNode;

    // ── Look ──────────────────────────────────────────────────────────────────

    private Transform rotor, gauge;
    private Renderer lamp;
    private Vector3 gaugeScale;
    private MaterialPropertyBlock props;
    private Color shownLamp = Color.clear;
    private float spin, gaugeShown = -1f;

    /// <summary>Turns per second of the Rotor right now.</summary>
    protected virtual float RotorSpeed => 0f;
    protected virtual Vector3 RotorAxis => Vector3.forward;
    protected virtual Color LampColor => Color.black;

    protected static readonly Color Green = new(0.25f, 1f, 0.35f);
    protected static readonly Color Amber = new(1f, 0.6f, 0.1f);
    protected static readonly Color Red = new(0.8f, 0.08f, 0.05f);

    protected virtual void Awake()
    {
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Rotor") rotor = t;
            else if (t.name == "Gauge") { gauge = t; gaugeScale = t.localScale; }
            else if (t.name == "Lamp") lamp = t.GetComponent<Renderer>();
        }
        props = new MaterialPropertyBlock();
    }

    protected virtual void Update()
    {
        if (rotor != null)
        {
            spin = Mathf.MoveTowards(spin, RotorSpeed, Time.deltaTime * 1.5f);
            if (spin > 0.001f) rotor.Rotate(RotorAxis, spin * 360f * Time.deltaTime, Space.Self);
        }
        if (gauge != null)
        {
            float g = Mathf.MoveTowards(Mathf.Max(0f, gaugeShown), Power.level, Time.deltaTime);
            if (!Mathf.Approximately(g, gaugeShown))
            {
                gaugeShown = g;
                gauge.localScale = new Vector3(gaugeScale.x, gaugeScale.y * Mathf.Max(0.02f, g), gaugeScale.z);
            }
        }
        if (lamp != null && LampColor != shownLamp)
        {
            shownLamp = LampColor;
            lamp.GetPropertyBlock(props);
            props.SetColor("_BaseColor", shownLamp);
            props.SetColor("_EmissionColor", shownLamp * 2.5f);
            lamp.SetPropertyBlock(props);
        }
    }
}
