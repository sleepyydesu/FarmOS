// Scripts/World/OreDefinition.cs
using UnityEngine;

[CreateAssetMenu(fileName = "OreDefinition", menuName = "Game/Ore Definition")]
public class OreDefinition : ScriptableObject
{
    public string oreName;
    public ItemDefinition itemDefinition;  // what item drops into conveyor
    public Color gizmoColor = Color.white;
    public Sprite icon;
}