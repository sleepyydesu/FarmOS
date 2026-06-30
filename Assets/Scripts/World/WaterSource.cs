// Scripts/World/WaterSource.cs
using UnityEngine;

public class WaterSource : MonoBehaviour
{
    [Header("Source Settings")]
    public bool isInfinite = true;     // rivers = infinite, puddles = finite
    public float waterAmount = 1000f;
    public float pumpRate = 20f;      // litres per second

    private WaterPumpBlock assignedPump = null;

    public void AssignPump(WaterPumpBlock pump) => assignedPump = pump;
    public void UnassignPump() => assignedPump = null;

    public float ExtractWater(float deltaTime)
    {
        if (assignedPump == null) return 0f;
        if (!isInfinite && waterAmount <= 0f) return 0f;

        float extracted = pumpRate * deltaTime;

        if (!isInfinite)
        {
            extracted = Mathf.Min(extracted, waterAmount);
            waterAmount -= extracted;
        }

        return extracted;
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.2f, 0.5f, 1f, 0.5f);
        Gizmos.DrawSphere(transform.position, 1.5f);
    }
}