// Assets/Editor/CombatSystemSetup.cs
//
// FarmOS ▸ Combat ▸ Setup Combat System   (safe to run again)
//
//   • "Bot" layer, emissive material for the bot's eye.
//   • Prefabs/Enemy/RaidBot.prefab, ShooterBot.prefab and Prefabs/Combat/Sawblade.prefab, from the
//     Blender models in Resources/FarmArt (sources in F:\Blender\FarmOS).
//   • Items: Wood Axe (model + stats on the existing asset), Potato Cannon,
//     Sawblade, Bot Capsule, Shooter Capsule, Potato, Tomato, Tomato Seeds. Crops: Crop_Potato,
//     Crop_Tomato. How tough trees are: TreeResource.
//   • Resources/UI/CombatHUD.prefab, if it doesn't exist yet.
//   • PlayerHealth on the Player prefab; CombatManager and RaidManager next to
//     FarmManager, CombatToolController on BuildingSystem, in GameWorld.
//   • Icons for items that don't have one.
//
// Running it again resets the item and crop numbers below, but not the HUD
// prefab or the raid settings in the scene.
using System.IO;
using System.Reflection;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

public static class CombatSystemSetup
{
    const string Art       = "Assets/Resources/FarmArt/";
    const string BotPath   = "Assets/Prefabs/Enemy/RaidBot.prefab";
    const string ShooterPath = "Assets/Prefabs/Enemy/ShooterBot.prefab";
    const string SawPath   = "Assets/Prefabs/Combat/Sawblade.prefab";
    const string PlayerPath = "Assets/Prefabs/Player/Player.prefab";
    const string HudPath   = "Assets/Resources/UI/CombatHUD.prefab";
    const string ToolDir   = "Assets/ScriptableObjects/Data/Items/Tools";
    const string FarmDir   = "Assets/ScriptableObjects/Data/Items/Farming";
    const string CombatDir = "Assets/ScriptableObjects/Data/Items/Combat";
    const string CropDir   = "Assets/ScriptableObjects/Data/Crops";
    const string ScenePath = "Assets/Scenes/GameWorld.unity";

    [MenuItem("FarmOS/Combat/Setup Combat System")]
    public static void Setup()
    {
        foreach (string d in new[] { "Assets/Prefabs/Enemy", "Assets/Prefabs/Combat", "Assets/Materials/Combat", CombatDir })
            Directory.CreateDirectory(d);
        AssetDatabase.Refresh();

        EnsureLayer("Bot");
        Remap(Art + "RaidBot.fbx", "Bot_Glow", Glow("Assets/Materials/Combat/Bot_Glow.mat", new Color(1f, 0.62f, 0.12f)));
        foreach (string f in new[] { "ShooterBot", "ShooterCapsule_Held" })
            Remap(Art + f + ".fbx", "Shooter_Glow", Glow("Assets/Materials/Combat/Shooter_Glow.mat", new Color(0.05f, 0.85f, 1f)));
        Remap(Art + "BotCapsule_Held.fbx", "Bot_Glow", AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Combat/Bot_Glow.mat"));

        SetFishNetPostProcess(false);
        GameObject bot, shooter, saw;
        try { bot = BuildBot(BotPath, "RaidBot", false); shooter = BuildBot(ShooterPath, "ShooterBot", true); saw = BuildSaw(); }
        finally { SetFishNetPostProcess(true); }

        Items(saw, bot, shooter);
        if (AssetDatabase.LoadAssetAtPath<GameObject>(HudPath) == null) BuildHud();
        PlayerPrefab();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (!EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs"))
            Debug.LogWarning("[CombatSetup] Run Tools ▸ Fish-Networking ▸ Utility ▸ Refresh Default Prefabs manually.");

        WireScene(bot, shooter);

        try { ItemIconGenerator.GenerateMissing(); }
        catch (System.Exception e) { Debug.LogWarning("[CombatSetup] Icon generation failed: " + e.Message); }

        AssetDatabase.SaveAssets();
        Debug.Log("[CombatSetup] Done.");
    }

    // ── Play mode helpers ─────────────────────────────────────────────────────

    [MenuItem("FarmOS/Combat/Start Raid Now (Play mode)")]
    static void RaidNow() => RaidManager.Instance.ServerForceRaid();

    [MenuItem("FarmOS/Combat/Spawn One Bot (Play mode)")]
    static void OneBot()
    {
        Transform p = PlayerController.Instance.transform;
        Vector3 at = p.position + p.forward * 8f;
        at.y = FarmGrid.GroundHeight(at.x, at.z) + 0.1f;
        RaidManager.Instance.ServerSpawnBot(at, p.position);
    }

    [MenuItem("FarmOS/Combat/Start Raid Now (Play mode)", true)]
    [MenuItem("FarmOS/Combat/Spawn One Bot (Play mode)", true)]
    static bool InWorld() => Application.isPlaying && RaidManager.Instance != null && PlayerController.Instance != null &&
                             FishNet.InstanceFinder.IsServerStarted;

    // ══════════════════════════════════════════════════════════════════════════
    //  Prefabs
    // ══════════════════════════════════════════════════════════════════════════

    static GameObject BuildBot(string path, string art, bool shooter)
    {
        GameObject root = Open(path, art);
        try
        {
            root.layer = LayerMask.NameToLayer("Bot");
            Ensure<NetworkObject>(root);
            ServerAuthoritative(Ensure<NetworkTransform>(root));

            Rigidbody rb = Ensure<Rigidbody>(root);
            rb.mass = 70f;
            rb.freezeRotation = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;

            // Shoulders and below. The head sphere sits on top with its own collider.
            CapsuleCollider cap = Ensure<CapsuleCollider>(root);
            cap.radius = shooter ? 0.28f : 0.36f;
            cap.height = shooter ? 1.46f : 1.18f;
            cap.center = new Vector3(0f, cap.height / 2f, 0f);
            cap.sharedMaterial = Slippery();

            RaidBot bot = Ensure<RaidBot>(root);
            Stats(bot, shooter);
            Transform model = Model(root, art);
            bot.body = Find(model, "Body");
            bot.head = Find(model, "Head");
            bot.armL = Find(model, "ArmL");
            bot.armR = Find(model, "ArmR");
            bot.legL = Find(model, "LegL");
            bot.legR = Find(model, "LegR");

            // Not on the moving head mesh: hits should be judged the same on every machine.
            Transform hit = root.transform.Find("HeadHitbox");
            if (hit == null) { hit = new GameObject("HeadHitbox").transform; hit.SetParent(root.transform, false); }
            hit.gameObject.layer = root.layer;
            hit.localPosition = shooter ? new Vector3(0f, 1.72f, 0.04f) : new Vector3(0f, 1.46f, 0.02f);
            SphereCollider head = Ensure<SphereCollider>(hit.gameObject);
            head.radius = shooter ? 0.27f : 0.36f;
            head.sharedMaterial = cap.sharedMaterial;
            bot.headCollider = head;

            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { Close(root, path); }
    }

    static void Stats(RaidBot b, bool shooter)
    {
        b.kind = shooter ? RaidBot.BotKind.Shooter : RaidBot.BotKind.Raider;
        b.eyeHeight = shooter ? 1.72f : 1.5f;
        b.maxHealth = shooter ? 70f : 100f;
        b.walkSpeed = shooter ? 2.4f : 2.6f;
        b.chaseSpeed = shooter ? 4.2f : 4.4f;

        b.preferredRange = shooter ? 18f : 4.8f;
        b.tooClose = shooter ? 9f : 3.6f;
        b.sightRange = shooter ? 40f : 24f;
        b.sightAngle = shooter ? 200f : 150f;
        b.hearRange = shooter ? 10f : 7f;

        b.playerDamage = shooter ? 5f : 11f;
        b.attackRange = shooter ? 1.7f : 2.6f;
        b.attackInterval = 1.3f;
        b.attackWindup = 0.4f;
        b.hitsPerCrop = 4;

        b.shotDamage = 8f;
        b.boltSpeed = 36f;
        b.shootRange = 34f;
        b.shotInterval = 1.7f;
        b.shotWindup = 0.5f;
        b.shotSpread = 0.4f;
        b.muzzle = new Vector3(0.29f, 1.36f, 1.12f);
    }

    static GameObject BuildSaw()
    {
        GameObject root = Open(SawPath, "Sawblade");
        try
        {
            root.layer = LayerMask.NameToLayer("Block");
            Ensure<NetworkObject>(root);
            ServerAuthoritative(Ensure<NetworkTransform>(root));
            SawbladeBlock blade = Ensure<SawbladeBlock>(root);
            blade.botDamagePerSecond = 160f;
            blade.bladeRadius = 1.15f;          // the model's size
            blade.bitesPerTree = 3;
            Model(root, "Sawblade");

            // Solid over the whole disc, frictionless. See SawbladeBlock.
            foreach (BoxCollider old in root.GetComponents<BoxCollider>()) Object.DestroyImmediate(old, true);
            MeshCollider disc = Ensure<MeshCollider>(root);
            disc.sharedMesh = DiscMesh("Assets/Prefabs/Combat/SawbladeCollider.asset", blade.bladeRadius, 0.09f, 24);
            disc.convex = true;
            disc.isTrigger = false;
            disc.sharedMaterial = Frictionless("Assets/Materials/Combat/Sawblade.physicMaterial");
            return PrefabUtility.SaveAsPrefabAsset(root, SawPath);
        }
        finally { Close(root, SawPath); }
    }

    static void PlayerPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PlayerPath);
        try
        {
            if (root.GetComponent<PlayerHealth>() != null) return;
            root.AddComponent<PlayerHealth>();
            PrefabUtility.SaveAsPrefabAsset(root, PlayerPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Items and crops
    // ══════════════════════════════════════════════════════════════════════════

    static void Items(GameObject sawPrefab, GameObject botPrefab, GameObject shooterPrefab)
    {
        ItemDefinition potato = Item(FarmDir, "Item_Potato", "Potato",
            "Plant it on tilled soil to grow more: ripe in about 2.5 minutes of wet soil. Also what the Potato Cannon shoots.",
            ItemCategory.Resource, 64, 0.2f, "Potato_Held");
        ItemDefinition tomato = Item(FarmDir, "Item_Tomato", "Tomato",
            "Ripe, red and juicy.", ItemCategory.Resource, 64, 0.15f, "Tomato_Held");
        ItemDefinition tomatoSeeds = Item(FarmDir, "Item_TomatoSeeds", "Tomato Seeds",
            "Plant on tilled soil and keep it watered. Ripe in about 3.5 minutes of wet soil.",
            ItemCategory.Resource, 64, 0.05f, "TomatoSeeds_Held");

        // A potato is its own seed. It comes back as produce, so no separate seed drop;
        // seedItem is still set so that digging up an unripe plant returns the potato.
        potato.plantsCrop = Crop("Crop_Potato", "Potato", 150f, potato, 3, 5, potato, 0, 0,
            new Color(0.22f, 0.45f, 0.13f), new Color(0.72f, 0.55f, 0.32f), 0.4f, 3);
        tomatoSeeds.plantsCrop = Crop("Crop_Tomato", "Tomato", 210f, tomato, 3, 6, tomatoSeeds, 1, 2,
            new Color(0.20f, 0.48f, 0.18f), new Color(0.88f, 0.18f, 0.12f), 0.8f, 2);

        ItemDefinition axe = Item(ToolDir, "Item_WoodAxe", "Wood Axe",
            "Click to swing. Wrecks a bot in three hits. Fells a tree in ten swings and is the only hand tool that clears stumps. For a lot of wood, build a saw.",
            ItemCategory.Tool, 1, 2f, "Axe_Held");
        axe.toolBehaviour = ToolBehaviour.Axe;
        axe.axeTier = 1;
        axe.chopPower = 2;
        axe.attackDamage = 35f;
        axe.attackInterval = 0.62f;
        axe.attackRange = 2.7f;

        ItemDefinition cannon = Item(CombatDir, "Item_PotatoCannon", "Potato Cannon",
            "Shoots the potatoes in your backpack, and plants them if they land on an empty tilled bed. 20 damage to the body, double for a headshot. Hold right-click to aim down the sights.",
            ItemCategory.Tool, 1, 4f, "PotatoCannon_Held");
        cannon.toolBehaviour = ToolBehaviour.PotatoCannon;
        cannon.ammoItem = potato;
        cannon.attackDamage = 20f;
        cannon.headshotMultiplier = 2f;
        cannon.attackInterval = 0.5f;
        cannon.projectileSpeed = 80f;

        ItemDefinition saw = Item(CombatDir, "Item_Sawblade", "Sawblade",
            "Put it on a Bearing and wire an Engine to the bearing. While it spins it cuts bots, and on the front of a car it goes through a tree in about a second, stump and all.",
            ItemCategory.Block, 50, 18f, null);
        saw.blockPrefab = sawPrefab;
        saw.blockWeight = 18f;
        saw.blockDurability = 200;

        ItemDefinition capsule = Item(CombatDir, "Item_BotCapsule", "Bot Capsule",
            "Click the ground to let a raid bot out, for testing your defences. Bots ignore players in creative: press G to fight it.",
            ItemCategory.Interactive, 16, 5f, "BotCapsule_Held");
        capsule.deployablePrefab = botPrefab;
        capsule.deployHoverHeight = 0.1f;

        ItemDefinition sniper = Item(CombatDir, "Item_ShooterCapsule", "Shooter Capsule",
            "Click the ground to let a shooter bot out. It snipes from far away and aims ahead of you. Bots ignore players in creative: press G to fight it.",
            ItemCategory.Interactive, 16, 5f, "ShooterCapsule_Held");
        sniper.deployablePrefab = shooterPrefab;
        sniper.deployHoverHeight = 0.1f;

        // A fist is 1 hit, the Wood Axe 2, a saw a third of the tree. Stumps take half.
        var tree = AssetDatabase.LoadAssetAtPath<ResourceDefinition>("Assets/ScriptableObjects/Data/Resources/TreeResource.asset");
        if (tree != null) { tree.hitsToDestroy = 20; EditorUtility.SetDirty(tree); }

        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>("Assets/Resources/ItemRegistry.asset");
        foreach (ItemDefinition i in new[] { axe, cannon, saw, capsule, sniper, potato, tomatoSeeds, tomato })
        {
            EditorUtility.SetDirty(i);
            if (!registry.items.Contains(i)) registry.items.Add(i);
        }
        EditorUtility.SetDirty(registry);

        using (var edit = new PrefabUtility.EditPrefabContentsScope(SawPath))
            edit.prefabContentsRoot.GetComponent<SawbladeBlock>().definition = saw;
    }

    static ItemDefinition Item(string dir, string asset, string name, string desc, ItemCategory cat,
                               int stack, float weight, string heldModel)
    {
        string path = $"{dir}/{asset}.asset";
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (item == null)
        {
            item = ScriptableObject.CreateInstance<ItemDefinition>();
            AssetDatabase.CreateAsset(item, path);
        }
        item.itemName = name;
        item.description = desc;
        item.category = cat;
        item.maxStack = stack;
        item.weight = weight;
        item.heldPrefab = heldModel != null ? AssetDatabase.LoadAssetAtPath<GameObject>($"{Art}{heldModel}.fbx") : null;
        EditorUtility.SetDirty(item);
        return item;
    }

    static CropDefinition Crop(string asset, string name, float seconds, ItemDefinition produce, int pMin, int pMax,
                               ItemDefinition seed, int sMin, int sMax, Color stem, Color ripe, float height, int perRow)
    {
        string path = $"{CropDir}/{asset}.asset";
        var c = AssetDatabase.LoadAssetAtPath<CropDefinition>(path);
        if (c == null)
        {
            c = ScriptableObject.CreateInstance<CropDefinition>();
            AssetDatabase.CreateAsset(c, path);
        }
        c.cropName = name;
        c.stages = 4;                       // models: Resources/FarmArt/<asset>_S0.._S3
        c.secondsToGrow = seconds;
        c.produce = produce; c.produceMin = pMin; c.produceMax = pMax;
        c.seedItem = seed;   c.seedsMin = sMin;   c.seedsMax = sMax;
        c.stemColor = stem;  c.ripeColor = ripe;
        c.ripeHeight = height;
        c.plantsPerRow = perRow;
        EditorUtility.SetDirty(c);
        return c;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  HUD
    // ══════════════════════════════════════════════════════════════════════════

    static Font font;
    static Sprite round;

    [MenuItem("FarmOS/Combat/Build Combat HUD")]
    public static void BuildHud()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        round = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        Vector2 mid = new(0.5f, 0.5f), top = new(0.5f, 1f);

        var root = new GameObject("CombatHUD", typeof(RectTransform));
        Stretch((RectTransform)root.transform);
        var hud = root.AddComponent<CombatHUD>();

        // Full screen first, so everything else draws over it.
        RectTransform hurt = Img(root.transform, "HurtFlash", mid, mid, Vector2.zero, Vector2.zero, new Color(0.75f, 0.05f, 0.02f, 1f), null);
        Stretch(hurt);
        hud.hurtFlash = hurt.gameObject.AddComponent<CanvasGroup>();

        // Health, bottom left.
        RectTransform health = Rect(root.transform, "Health", Vector2.zero, Vector2.zero, new Vector2(36f, 34f), new Vector2(300f, 34f));
        hud.healthGroup = health.gameObject.AddComponent<CanvasGroup>();
        RectTransform back = Img(health, "Back", mid, mid, Vector2.zero, Vector2.zero, new Color(0.05f, 0.055f, 0.06f, 0.82f), round);
        Stretch(back);
        RectTransform well = Rect(back, "Well", Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        Stretch(well); well.offsetMin = new Vector2(5f, 5f); well.offsetMax = new Vector2(-5f, -5f);
        RectTransform fill = Img(well, "Fill", mid, mid, Vector2.zero, Vector2.zero, hud.healthy, round);
        Stretch(fill);
        hud.healthFill = fill;
        hud.healthFillImage = fill.GetComponent<Image>();
        hud.healthText = Label(health, "Value", "100", 20, TextAnchor.MiddleCenter, mid, Vector2.zero, new Vector2(120f, 30f));

        // Potatoes left, bottom right.
        RectTransform ammo = Img(root.transform, "Ammo", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-36f, 34f), new Vector2(150f, 52f), new Color(0.05f, 0.055f, 0.06f, 0.82f), round);
        hud.ammoGroup = ammo.gameObject;
        hud.ammoText = Label(ammo, "Count", "0", 28, TextAnchor.MiddleRight, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(70f, 40f));
        Text ammoName = Label(ammo, "Name", "Potatoes", 14, TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(80f, 40f));
        ammoName.color = new Color(0.8f, 0.8f, 0.8f);

        // Raid banner and counter, top middle.
        RectTransform banner = Img(root.transform, "Banner", top, top, new Vector2(0f, -70f), new Vector2(560f, 96f), new Color(0.05f, 0.055f, 0.06f, 0.85f), round);
        hud.bannerGroup = banner.gameObject.AddComponent<CanvasGroup>();
        Img(banner, "Accent", top, top, new Vector2(0f, -4f), new Vector2(540f, 3f), new Color(0.95f, 0.30f, 0.18f), null);
        hud.bannerTitle = Label(banner, "Title", "RAID", 30, TextAnchor.MiddleCenter, top, new Vector2(0f, -12f), new Vector2(540f, 38f));
        hud.bannerTitle.color = new Color(1f, 0.45f, 0.32f);
        hud.bannerText = Label(banner, "Text", "Bots are heading for your farm", 18, TextAnchor.MiddleCenter, top, new Vector2(0f, -54f), new Vector2(540f, 28f));
        hud.bannerText.fontStyle = FontStyle.Normal;
        RectTransform raid = Img(root.transform, "RaidCounter", top, top, new Vector2(0f, -44f), new Vector2(230f, 34f), new Color(0.05f, 0.055f, 0.06f, 0.82f), round);
        hud.raidGroup = raid.gameObject;
        hud.raidText = Label(raid, "Text", "RAID  ·  5 bots left", 16, TextAnchor.MiddleCenter, mid, Vector2.zero, new Vector2(220f, 30f));
        hud.raidText.color = new Color(1f, 0.55f, 0.42f);

        // Hit marker around the crosshair.
        RectTransform marker = Rect(root.transform, "HitMarker", mid, mid, Vector2.zero, new Vector2(60f, 60f));
        hud.hitMarker = marker.gameObject.AddComponent<CanvasGroup>();
        hud.hitMarkerLines = new Graphic[4];
        for (int i = 0; i < 4; i++)
        {
            float a = 45f + 90f * i;
            Vector2 dir = new(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad));
            RectTransform line = Img(marker, "Line" + i, mid, mid, dir * 17f, new Vector2(13f, 2.5f), Color.white, null);
            line.localRotation = Quaternion.Euler(0f, 0f, a);
            hud.hitMarkerLines[i] = line.GetComponent<Image>();
        }

        Text toast = Label(root.transform, "Toast", "", 18, TextAnchor.MiddleCenter, mid, new Vector2(0f, -110f), new Vector2(500f, 30f));
        hud.toastText = toast;
        hud.toastGroup = toast.gameObject.AddComponent<CanvasGroup>();

        RectTransform ko = Img(root.transform, "KnockedOut", mid, mid, Vector2.zero, Vector2.zero, new Color(0.04f, 0.01f, 0.01f, 0.82f), null);
        Stretch(ko);
        hud.knockedOut = ko.gameObject.AddComponent<CanvasGroup>();
        Label(ko, "Title", "KNOCKED OUT", 54, TextAnchor.MiddleCenter, mid, new Vector2(0f, 24f), new Vector2(900f, 70f)).color = new Color(1f, 0.42f, 0.32f);
        Label(ko, "Text", "Waking up at the spawn point…", 22, TextAnchor.MiddleCenter, mid, new Vector2(0f, -32f), new Vector2(900f, 36f)).fontStyle = FontStyle.Normal;

        foreach (CanvasGroup g in root.GetComponentsInChildren<CanvasGroup>(true)) { g.blocksRaycasts = false; g.interactable = false; }

        PrefabUtility.SaveAsPrefabAsset(root, HudPath);
        Object.DestroyImmediate(root);
        Debug.Log("[CombatSetup] Built " + HudPath);
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    static RectTransform Rect(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        r.SetParent(parent, false);
        r.anchorMin = r.anchorMax = anchor;
        r.pivot = pivot;
        r.sizeDelta = size;
        r.anchoredPosition = pos;
        return r;
    }

    static RectTransform Img(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, Color color, Sprite sprite)
    {
        RectTransform r = Rect(parent, name, anchor, pivot, pos, size);
        var img = r.gameObject.AddComponent<Image>();
        img.color = color;
        img.sprite = sprite;
        if (sprite != null) img.type = Image.Type.Sliced;
        img.raycastTarget = false;
        return r;
    }

    static Text Label(Transform parent, string name, string text, int size, TextAnchor align, Vector2 anchor, Vector2 pos, Vector2 box)
    {
        RectTransform r = Rect(parent, name, anchor, anchor, pos, box);
        var t = r.gameObject.AddComponent<Text>();
        t.font = font;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = FontStyle.Bold;
        t.alignment = align;
        t.color = Color.white;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        var sh = r.gameObject.AddComponent<Shadow>();
        sh.effectColor = new Color(0f, 0f, 0f, 0.6f);
        return t;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Scene
    // ══════════════════════════════════════════════════════════════════════════

    static void WireScene(GameObject bot, GameObject shooter)
    {
        // Additive when it isn't open, so whatever scene is being edited stays open.
        UnityEngine.SceneManagement.Scene opened = default;
        if (Object.FindFirstObjectByType<FarmManager>() == null)
            opened = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);

        FarmManager farm = Object.FindFirstObjectByType<FarmManager>();
        BuildingSystem building = Object.FindFirstObjectByType<BuildingSystem>();
        if (farm == null || building == null)
        {
            Debug.LogError("[CombatSetup] GameWorld has no FarmManager or BuildingSystem — run the farming and vehicle setups first.");
            return;
        }

        Ensure<CombatManager>(farm.gameObject);
        RaidManager raids = Ensure<RaidManager>(farm.gameObject);
        raids.botPrefab = bot.GetComponent<NetworkObject>();
        raids.shooterPrefab = shooter.GetComponent<NetworkObject>();
        Ensure<CombatToolController>(building.gameObject);
        EditorUtility.SetDirty(farm.gameObject);

        EditorSceneManager.MarkSceneDirty(farm.gameObject.scene);
        EditorSceneManager.SaveScene(farm.gameObject.scene);
        if (opened.IsValid()) EditorSceneManager.CloseScene(opened, true);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    static T Ensure<T>(GameObject g) where T : Component
    {
        T c = g.GetComponent<T>();
        return c != null ? c : g.AddComponent<T>();
    }

    // Edit the existing prefab in place when there is one, so its network id and references survive.
    static GameObject Open(string path, string name) =>
        AssetDatabase.LoadAssetAtPath<GameObject>(path) != null ? PrefabUtility.LoadPrefabContents(path) : new GameObject(name);

    static void Close(GameObject root, string path)
    {
        if (EditorSceneManager.IsPreviewScene(root.scene)) PrefabUtility.UnloadPrefabContents(root);
        else Object.DestroyImmediate(root);
    }

    static Transform Model(GameObject root, string art)
    {
        Transform old = root.transform.Find("Model");
        if (old != null) Object.DestroyImmediate(old.gameObject);

        var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{Art}{art}.fbx");
        GameObject m = Object.Instantiate(src, root.transform);
        m.name = "Model";
        m.transform.localPosition = Vector3.zero;
        foreach (Transform t in m.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = root.layer;
        return m.transform;
    }

    static Transform Find(Transform t, string name)
    {
        foreach (Transform c in t.GetComponentsInChildren<Transform>(true)) if (c.name == name) return c;
        Debug.LogError($"[CombatSetup] The bot model has no part called {name}.");
        return null;
    }

    static void ServerAuthoritative(NetworkTransform nt)
    {
        var so = new SerializedObject(nt);
        so.FindProperty("_clientAuthoritative").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>A flat disc on the XZ plane, centred, for a convex collider.</summary>
    static Mesh DiscMesh(string path, float radius, float thick, int sides)
    {
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool create = m == null;
        if (create) m = new Mesh { name = "SawbladeCollider" };
        var v = new Vector3[sides * 2];
        var t = new System.Collections.Generic.List<int>();
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides;
            v[i] = new Vector3(Mathf.Cos(a) * radius, -thick / 2f, Mathf.Sin(a) * radius);
            v[i + sides] = new Vector3(v[i].x, thick / 2f, v[i].z);
        }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            t.AddRange(new[] { i, i + sides, j, j, i + sides, j + sides });
            if (i > 0 && i < sides - 1) { t.AddRange(new[] { 0, i, i + 1 }); t.AddRange(new[] { sides, sides + i + 1, sides + i }); }
        }
        m.Clear();
        m.vertices = v;
        m.triangles = t.ToArray();
        m.RecalculateNormals();
        m.RecalculateBounds();
        if (create) AssetDatabase.CreateAsset(m, path);
        else EditorUtility.SetDirty(m);
        return m;
    }

    static PhysicsMaterial Frictionless(string path)
    {
        var m = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
        if (m != null) return m;
        m = new PhysicsMaterial("Sawblade")
        {
            dynamicFriction = 0f, staticFriction = 0f, bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum,
        };
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static PhysicsMaterial Slippery()
    {
        const string path = "Assets/Materials/Combat/Bot.physicMaterial";
        var m = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
        if (m != null) return m;
        m = new PhysicsMaterial("Bot")
        {
            dynamicFriction = 0f, staticFriction = 0f, bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum,
        };
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Material Glow(string path, Color c)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool create = m == null;
        if (create) m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", c);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", c * 1.6f);      // brighter washes the colour out
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        if (create) AssetDatabase.CreateAsset(m, path);
        else EditorUtility.SetDirty(m);
        return m;
    }

    static void Remap(string modelPath, string source, Material to)
    {
        var imp = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (imp == null) { Debug.LogError("[CombatSetup] Missing model " + modelPath); return; }
        imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), source), to);
        imp.SaveAndReimport();
    }

    static void EnsureLayer(string name)
    {
        if (LayerMask.NameToLayer(name) >= 0) return;
        var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        SerializedProperty layers = tags.FindProperty("layers");
        for (int i = 8; i < layers.arraySize; i++)
        {
            if (!string.IsNullOrEmpty(layers.GetArrayElementAtIndex(i).stringValue)) continue;
            layers.GetArrayElementAtIndex(i).stringValue = name;
            tags.ApplyModifiedProperties();
            return;
        }
        Debug.LogError("[CombatSetup] No free layer for " + name);
    }

    static void SetFishNetPostProcess(bool enabled)
    {
        foreach (Assembly asm in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            System.Type t = asm.GetType("FishNet.Editing.PrefabCollectionGenerator.Generator", false);
            if (t == null) continue;
            t.GetField("IgnorePostProcess", BindingFlags.Public | BindingFlags.Static)?.SetValue(null, !enabled);
            return;
        }
    }
}
