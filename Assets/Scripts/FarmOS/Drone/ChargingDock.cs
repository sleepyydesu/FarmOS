// FarmOS — drone charging dock.
// Drones no longer recharge on their own: they must sit on (or hover just
// above) one of these pads. Deployable like the drone itself — place it from
// the hotbar, and the server spawns it owned by the placer.
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

namespace FarmOS
{
    public class ChargingDock : NetworkBehaviour
    {
        public static readonly List<ChargingDock> All = new List<ChargingDock>();

        [Header("Charging")]
        [Tooltip("Energy per second given to a drone on the pad.")]
        public float chargePerSecond = 9f;
        [Tooltip("Horizontal capture radius (m) around the pad center.")]
        public float radius = 0.9f;
        [Tooltip("How high above the pad a drone can hover and still charge (m).")]
        public float height = 2.2f;

        [Header("Charge light (auto-found: child named 'Lamp')")]
        public Renderer lamp;

        private float lampPulse;
        private bool droneInRange;

        private void Awake()
        {
            if (lamp == null)
            {
                Transform t = transform.Find("Lamp");
                if (t != null) lamp = t.GetComponent<Renderer>();
            }
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        /// <summary>Is this world position parked on / hovering over the pad?</summary>
        public bool IsInRange(Vector3 pos)
        {
            Vector3 d = pos - transform.position;
            float h = d.y;
            d.y = 0f;
            return h > -0.5f && h <= height && d.sqrMagnitude <= radius * radius;
        }

        /// <summary>The nearest dock this position can charge from, or null.</summary>
        public static ChargingDock DockAt(Vector3 pos)
        {
            foreach (ChargingDock dock in All)
                if (dock != null && dock.IsInRange(pos)) return dock;
            return null;
        }

        // ── Lamp glow: green pulse while a drone is charging ────────────────
        private void Update()
        {
            if (lamp == null) return;

            droneInRange = false;
            foreach (DroneController d in DroneController.All)
                if (d != null && IsInRange(d.transform.position)) { droneInRange = true; break; }

            lampPulse += Time.deltaTime * 3f;
            Color c;
            if (droneInRange)
                c = Color.Lerp(new Color(0.2f, 0.9f, 0.4f), new Color(0.5f, 1f, 0.7f),
                               (Mathf.Sin(lampPulse) + 1f) * 0.5f);
            else
                c = new Color(0.15f, 0.35f, 0.22f);

            lamp.material.color = c;
        }
    }
}
