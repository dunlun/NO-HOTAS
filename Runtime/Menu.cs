using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using HarmonyLib;
using UnityEngine.UI;

namespace NoHotas
{
    public sealed class HotasPage : MonoBehaviour
    {
        void OnEnable() { Plugin.Show(this, true); }
        void OnDisable() { Plugin.Show(this, false); }
    }

    public sealed partial class Plugin
    {
        HotasPage page;
        RectTransform body;
        const int BodySize = 15;
        const int HeadingSize = 16;
        TMP_FontAsset face, buttonFace, headingFace, fallback;
        Texture2D cornerTexture;
        Sprite rounded;
        SettingsMenuButton controlsTab;
        bool dirty;
        TMP_InputField searchInput;
        int category;
        float scrollTop;
        ScrollRect list;
        Vector2 layoutSize;
        readonly List<Action> live = new List<Action>();

        static void AddTab(SettingsMenu __instance)
        {
            try
            {
                var tabs = __instance.GetComponentsInChildren<SettingsMenuButton>(true);
                var source = Array.Find(tabs, t => t.MenuPrefab && t.MenuPrefab.GetComponentInChildren<ControlsMenu>(true));
                if (!source) source = Array.Find(tabs, t => t.gameObject.activeInHierarchy && t.MenuPrefab);
                if (!source) { self.Logger.LogWarning("No Settings tabs found."); return; }
                self.controlsTab = source;
                var sample = source.MenuPrefab.GetComponentInChildren<TMP_Text>(true);
                self.fallback = sample && sample.font ? sample.font : TMP_Settings.defaultFontAsset;
                var parent = source.transform.parent;
                if (parent.Find("NO-HOTAS")) return;
                // SettingsMenu instantiates the chosen prefab and destroys it on tab changes.
                // Keep the template active under an inactive parent so only its clone opens.
                var holder = new GameObject("HOTAS template");
                holder.SetActive(false);
                holder.transform.SetParent(__instance.transform, false);
                var template = new GameObject("HOTAS bindings", typeof(RectTransform));
                template.transform.SetParent(holder.transform, false);
                Fill((RectTransform)template.transform);
                var layout = template.AddComponent<LayoutElement>();
                layout.flexibleWidth = layout.flexibleHeight = 1;
                template.AddComponent<HotasPage>();
                var tab = Instantiate(source, parent, false);
                tab.name = "NO-HOTAS";
                tab.MenuPrefab = template;
                tab.transform.SetSiblingIndex(source.transform.GetSiblingIndex()+1);
                foreach (var t in tab.GetComponentsInChildren<TMP_Text>(true)) t.text = "HOTAS";
                foreach (var t in tab.GetComponentsInChildren<Text>(true)) t.text = "HOTAS";
                tab.GetComponent<Button>().interactable = true;
                if (!parent.GetComponent<LayoutGroup>() || !parent.GetComponent<LayoutGroup>().isActiveAndEnabled)
                {
                    // Fixed-position menus: share the original button's slot.
                    var a = (RectTransform)source.transform;
                    var b = (RectTransform)tab.transform;
                    float split = a.rect.width * .46f;
                    a.offsetMax -= new Vector2(split+2,0);
                    b.offsetMin += new Vector2(a.rect.width+4,0);
                }
                tab.gameObject.SetActive(true);
                self.Logger.LogInfo("HOTAS tab added to Settings.");
            }
            catch (Exception ex) { self.Logger.LogError(ex); }
        }

        static TMP_FontAsset MapperFont(object prefabs, string prefabName, object theme, string settingsName)
        {
            if (theme != null)
            {
                var field = AccessTools.Field(theme.GetType(),settingsName);
                var settings = field == null ? null : field.GetValue(theme);
                if (settings != null)
                {
                    var font = AccessTools.Field(settings.GetType(),"_font");
                    var asset = font == null ? null : font.GetValue(settings) as TMP_FontAsset;
                    if (asset) return asset;
                }
            }
            if (prefabs == null) return null;
            var source = AccessTools.Field(prefabs.GetType(),prefabName);
            var prefab = source == null ? null : source.GetValue(prefabs) as GameObject;
            var label = prefab ? prefab.GetComponentInChildren<TMP_Text>(true) : null;
            return label ? label.font : null;
        }

        void PrepareFont()
        {
            // Borrow the mapper's fonts, without changing its theme or owning its atlases.
            face = buttonFace = headingFace = null;
            try
            {
                var mapper = GameManager.controlMapper;
                if (mapper)
                {
                    var field = AccessTools.Field(mapper.GetType(),"prefabs");
                    var prefabs = field == null ? null : field.GetValue(mapper);
                    var theme = mapper.useThemeSettings ? mapper.themeSettings : null;
                    face = MapperFont(prefabs,"_inputGridLabel",theme,"_textSettings");
                    buttonFace = MapperFont(prefabs,"_button",theme,"_buttonTextSettings");
                    headingFace = MapperFont(prefabs,"_inputGridHeaderLabel",theme,"_textSettings");
                }
            }
            catch (Exception ex) { Logger.LogWarning("Mapper font lookup: " + ex.Message); }
            if (!face && GameManager.controlMapperCanvas)
            {
                var label = GameManager.controlMapperCanvas.GetComponentInChildren<TMP_Text>(true);
                if (label) face = label.font;
            }
            if (!face) face = fallback;
            if (!buttonFace) buttonFace = face;
            if (!headingFace) headingFace = face;
            if (face) Logger.LogInfo("HOTAS text: " + face.name + ", buttons: " + buttonFace.name);
        }

        static Image Surface(RectTransform r, float gray)
        {
            var image = r.GetComponent<Image>() ?? r.gameObject.AddComponent<Image>();
            image.color = new Color(gray,gray,gray,1);
            return image;
        }

        Image RoundedSurface(RectTransform r, float gray)
        {
            if (!rounded)
            {
                // Four texture samples per UI unit. Nine-slicing keeps the corner
                // radius constant from the small "+" button to the controller selector.
                const int size = 48, border = 16;
                const float radius = 14f;
                var pixels = new Color32[size*size];
                for (int y=0; y<size; y++)
                for (int x=0; x<size; x++)
                {
                    float dx = Mathf.Max(0,radius-Mathf.Min(x,size-1-x)-.5f);
                    float dy = Mathf.Max(0,radius-Mathf.Min(y,size-1-y)-.5f);
                    float alpha = Mathf.SmoothStep(0,1,.5f+(radius-Mathf.Sqrt(dx*dx+dy*dy))/4f);
                    pixels[y*size+x] = new Color32(255,255,255,(byte)Mathf.RoundToInt(alpha*255));
                }
                cornerTexture = new Texture2D(size,size,TextureFormat.RGBA32,false);
                cornerTexture.wrapMode = TextureWrapMode.Clamp;
                cornerTexture.filterMode = FilterMode.Bilinear;
                cornerTexture.SetPixels32(pixels);
                cornerTexture.Apply(false,true);
                rounded = Sprite.Create(cornerTexture,new Rect(0,0,size,size),new Vector2(.5f,.5f),
                    400f,0,SpriteMeshType.FullRect,new Vector4(border,border,border,border));
            }
            var image = Surface(r,gray);
            image.sprite = rounded;
            image.type = Image.Type.Sliced;
            return image;
        }

        internal static void Show(HotasPage p, bool enabled)
        {
            if (!self || (!enabled && self.page != p)) return;
            self.page = enabled ? p : null;
            self.open = enabled;
            self.live.Clear();
            self.scrollTop = 0;
            self.category = 0;
            self.filter = "";
            self.Cancel();
            self.LeaveAdvanced();
            self.undo.Clear(); self.redo.Clear();
            self.ResetPilot();
            if (!enabled) return;
            self.Release();
            self.BuildPage((RectTransform)p.transform);
        }

        static void Fill(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            r.SetParent(parent,false);
            r.anchorMin = new Vector2(x,1-y-h);
            r.anchorMax = new Vector2(x+w,1-y);
            r.offsetMin = new Vector2(3,2);
            r.offsetMax = new Vector2(-3,-2);
            return r;
        }

        TextMeshProUGUI Caption(Transform parent, string value, float x, float y, float w, float h, bool center=false)
        {
            var t = Box(parent,"Label",x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = face ? face : fallback;
            t.color = Color.white;
            t.enableAutoSizing = true;
            t.fontSizeMin = 10;
            t.fontSizeMax = BodySize;
            t.fontSize = BodySize;
            t.alignment = center ? TextAlignmentOptions.Center : TextAlignmentOptions.Left;
            t.raycastTarget = false;
            t.richText = false;
            t.text = value;
            return t;
        }

    }
}
