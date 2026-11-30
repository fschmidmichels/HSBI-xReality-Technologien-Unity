using System.Linq;
using System.Text;
using Oculus.Interaction.Editor.QuickActions;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Baut die MR-Startszene Hauptmenue aus BowlingMR: Rig + Passthrough + Menü mit drei Szenen-Buttons.
public static class MenuSetup
{
    const string MrScene = "Assets/Scenes/BowlingMR.unity";
    const string MenuScene = "Assets/Scenes/Hauptmenue.unity";

    public static string Run()
    {
        var log = new StringBuilder();
        var active = EditorSceneManager.GetActiveScene();
        if (active.isDirty && active.path != MenuScene) return "Abbruch: ungespeicherte Änderungen in " + active.path;

        if (!System.IO.File.Exists(MenuScene))
        {
            if (!AssetDatabase.CopyAsset(MrScene, MenuScene)) return "CopyAsset fehlgeschlagen";
            log.AppendLine("Szene kopiert");
        }
        var scene = EditorSceneManager.OpenScene(MenuScene, OpenSceneMode.Single);

        // Alles außer Rig, Passthrough und EventSystem entfernen
        var keep = new[] { "[BuildingBlock] Camera Rig", "[MR] Passthrough", "Pointable Canvas Module" };
        foreach (var go in scene.GetRootGameObjects())
        {
            if (keep.Contains(go.name)) continue;
            log.AppendLine("entfernt: " + go.name);
            Object.DestroyImmediate(go);
        }
        Lightmapping.lightingDataAsset = null;

        var rig = GameObject.Find("[BuildingBlock] Camera Rig");
        var head = rig.transform.Find("TrackingSpace/CenterEyeAnchor");

        // Canvas: 600 x 520 Einheiten, Scale 0,001 = 0,6 m x 0,52 m
        var canvasGo = new GameObject("SceneMenu", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var rt = (RectTransform)canvasGo.transform;
        rt.sizeDelta = new Vector2(600, 520);
        rt.localScale = Vector3.one * 0.001f;
        rt.position = new Vector3(0f, 1.3f, 0.7f);
        canvasGo.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 10;

        var sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        var bg = CreateImage("Background", rt, new Color(0.08f, 0.08f, 0.12f, 0.85f), sprite);
        Stretch(bg.rectTransform);

        var title = CreateText("Title", rt, "xReality Technologien\n<size=60%>Szene wählen</size>", 44, Color.white);
        title.rectTransform.anchoredPosition = new Vector2(0, 185);
        title.rectTransform.sizeDelta = new Vector2(560, 110);

        var menu = canvasGo.AddComponent<SceneMenu>();
        menu.head = head;

        AddButton(rt, menu, "Bowling VR", "Bowlinghalle, voll virtuell", "BowlingVR", new Color(0.15f, 0.40f, 0.85f), 55, sprite);
        AddButton(rt, menu, "Bowling MR", "Bahn im eigenen Raum (Passthrough)", "BowlingMR", new Color(0.70f, 0.25f, 0.55f), -60, sprite);
        AddButton(rt, menu, "SampleScene", "Ausgangsszene mit Würfel (Passthrough)", "SampleScene", new Color(0.20f, 0.55f, 0.35f), -175, sprite);

        // Interaktion: Poke (Finger / Controllerspitze) und Ray (Pinch / Trigger)
        var poke = QuickActionsAPI.AddPokeCanvasInteraction(canvasGo);
        var ray = QuickActionsAPI.AddRayCanvasInteraction(canvasGo);
        log.AppendLine("Poke: " + string.Join(", ", poke.Select(g => g.name)));
        log.AppendLine("Ray: " + string.Join(", ", ray.Select(g => g.name)));

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        // Build-Liste: Hauptmenü zuerst, alle Szenen aktiv
        var order = new[] { MenuScene, "Assets/Scenes/BowlingVR.unity", MrScene, "Assets/Scenes/SampleScene.unity" };
        var rest = EditorBuildSettings.scenes.Where(s => !order.Contains(s.path));
        EditorBuildSettings.scenes = order.Select(p => new EditorBuildSettingsScene(p, true)).Concat(rest).ToArray();
        AssetDatabase.SaveAssets();
        log.AppendLine("Build-Liste: " + string.Join(", ", EditorBuildSettings.scenes.Select(s => s.path + (s.enabled ? "" : " (aus)"))));
        return log.ToString();
    }

    static void AddButton(RectTransform parent, SceneMenu menu, string label, string sub, string sceneName, Color color, float y, Sprite sprite)
    {
        var img = CreateImage("Button_" + sceneName, parent, color, sprite);
        img.rectTransform.sizeDelta = new Vector2(520, 100);
        img.rectTransform.anchoredPosition = new Vector2(0, y);
        var button = img.gameObject.AddComponent<Button>();
        var colors = button.colors;
        colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
        colors.pressedColor = new Color(0.75f, 0.75f, 0.75f);
        button.colors = colors;
        UnityEventTools.AddStringPersistentListener(button.onClick, menu.LoadScene, sceneName);

        var text = CreateText("Text", img.rectTransform, label + "\n<size=55%>" + sub + "</size>", 38, Color.white);
        Stretch(text.rectTransform);
    }

    static Image CreateImage(string name, RectTransform parent, Color color, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Sliced;
        img.color = color;
        return img;
    }

    static TextMeshProUGUI CreateText(string name, RectTransform parent, string text, float size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.fontStyle = FontStyles.Bold;
        t.alignment = TextAlignmentOptions.Center;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
    }
}
