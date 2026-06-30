// Scripts/World/OilDeposit.cs
using UnityEngine;

public class OilDeposit : MonoBehaviour
{
    [Header("Deposit Settings")]
    public float totalOilAmount = 5000f;  // litres in this deposit
    public float currentOilAmount;
    public float pumpRate = 10f;    // litres per second when pump runs

    [Header("Danger Zone")]
    public float badTerrainRadius = 30f;    // units — rough terrain around deposit

    private OilPumpBlock assignedPump = null;
    public bool HasPump => assignedPump != null;
    public bool IsEmpty => currentOilAmount <= 0f;

    void Awake() => currentOilAmount = totalOilAmount;

    public void AssignPump(OilPumpBlock pump) => assignedPump = pump;
    public void UnassignPump() => assignedPump = null;

    // called by OilPumpBlock every frame while running
    public float ExtractOil(float deltaTime)
    {
        if (IsEmpty || assignedPump == null) return 0f;

        float extracted = Mathf.Min(pumpRate * deltaTime, currentOilAmount);
        currentOilAmount -= extracted;

        if (currentOilAmount <= 0f)
        {
            currentOilAmount = 0f;
            Debug.Log("Oil deposit depleted!");
        }

        return extracted;
    }

    public float GetFillPercent() => currentOilAmount / totalOilAmount;

    // ResourceSpawner calls this to check if a point is in a bad terrain zone
    public bool IsInBadTerrainZone(Vector3 worldPos)
    {
        return Vector3.Distance(
            new Vector3(transform.position.x, 0, transform.position.z),
            new Vector3(worldPos.x, 0, worldPos.z)
        ) < badTerrainRadius;
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.2f, 0.1f, 0f, 0.4f);
        Gizmos.DrawSphere(transform.position, 2f);

        // show bad terrain zone
        Gizmos.color = new Color(1f, 0.3f, 0f, 0.15f);
        Gizmos.DrawSphere(transform.position, badTerrainRadius);
    }
}