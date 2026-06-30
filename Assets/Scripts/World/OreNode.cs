// Scripts/World/OreNode.cs
using UnityEngine;

public class OreNode : MonoBehaviour
{
    [Header("Ore Type")]
    public OreDefinition oreDefinition;   // ScriptableObject

    [Header("Node State")]
    public float outputRate = 1f;         // units per second when drill is running
    public bool isDepleted = false;      // some nodes can run dry (optional)

    // The drill block placed on this node registers itself here
    private DrillBlock assignedDrill = null;
    public bool HasDrill => assignedDrill != null;

    public void AssignDrill(DrillBlock drill)
    {
        assignedDrill = drill;
        Debug.Log($"Drill assigned to {oreDefinition.oreName} node");
    }

    public void UnassignDrill()
    {
        assignedDrill = null;
    }

    // called by DrillBlock every second when running
    public ItemStack ExtractOre(float deltaTime)
    {
        if (isDepleted || assignedDrill == null) return null;

        float amount = outputRate * deltaTime;
        return new ItemStack(oreDefinition.itemDefinition, Mathf.FloorToInt(amount));
    }

    // visual pulse so players can see active nodes
    private void Update()
    {
        if (HasDrill)
            transform.localScale = Vector3.Lerp(transform.localScale,
                Vector3.one * 1.1f, Time.deltaTime * 3f);
        else
            transform.localScale = Vector3.Lerp(transform.localScale,
                Vector3.one, Time.deltaTime * 3f);
    }

    private void OnDrawGizmosSelected()
    {
        // show ore type color in scene view
        if (oreDefinition != null)
        {
            Gizmos.color = oreDefinition.gizmoColor;
            Gizmos.DrawWireSphere(transform.position, 1.5f);
        }
    }
}