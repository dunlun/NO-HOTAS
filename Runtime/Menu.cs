using System;
using System.Collections.Generic;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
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
        Text labelStyle;
        TMP_FontAsset face, fallback;
        Button buttonStyle;
        Image fieldStyle, panelStyle;
        bool dirty;
        TMP_InputField searchInput;
        int category;
        int scrollTop;
        const int Capacity = 12;
        const float RowHeight = .044f;
        const float ButtonScale = 1.2f;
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
                self.ReadStyles(source);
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

        void ReadStyles(SettingsMenuButton source)
        {
            var controls = source.MenuPrefab;
            panelStyle = controls.GetComponent<Image>();
            labelStyle = Array.Find(controls.GetComponentsInChildren<Text>(true),
                t => t.font && !t.GetComponentInParent<Selectable>() && !String.IsNullOrEmpty(t.text));
            if (!labelStyle) labelStyle = controls.GetComponentInChildren<Text>(true);
            buttonStyle = Array.Find(controls.GetComponentsInChildren<Button>(true),
                b => b.targetGraphic is Image && (b.GetComponentInChildren<Text>(true) || b.GetComponentInChildren<TMP_Text>(true)));
            if (!buttonStyle) buttonStyle = source.GetComponent<Button>();
            var field = controls.GetComponentInChildren<TMP_Dropdown>(true);
            fieldStyle = field ? field.targetGraphic as Image : null;
            var sample = controls.GetComponentInChildren<TMP_Text>(true);
            fallback = sample && sample.font ? sample.font : TMP_Settings.defaultFontAsset;
        }

        void PrepareFont()
        {
            if (face) return;
            var source = labelStyle && labelStyle.font && labelStyle.font.dynamic ? labelStyle.font :
                fallback && fallback.sourceFontFile ? fallback.sourceFontFile : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            try
            {
                face = TMP_FontAsset.CreateFontAsset(source,96,10,GlyphRenderMode.SDFAA,2048,2048,
                    AtlasPopulationMode.Dynamic,true);
                if (!face || !face.material || !face.TryAddCharacters("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"))
                    throw new InvalidOperationException("Missing glyphs");
                face.name = "NO-HOTAS SDF";
                face.fallbackFontAssetTable = new List<TMP_FontAsset>();
                if (fallback) face.fallbackFontAssetTable.Add(fallback);
                Logger.LogInfo("HOTAS text: 2048x2048 SDF, " + source.name);
            }
            catch (Exception ex)
            {
                ReleaseFont();
                Logger.LogWarning("Using game's TMP font: " + ex.Message);
            }
        }

        void ReleaseFont()
        {
            if (!face) return;
            foreach (var texture in face.atlasTextures) if (texture) Destroy(texture);
            if (face.material) Destroy(face.material);
            Destroy(face);
            face = null;
        }

        // Copy presentation only. Instantiating a complete Controls button would
        // also copy its serialized click events and settings controller.
        static Image Surface(RectTransform r, Image sample)
        {
            var image = r.gameObject.AddComponent<Image>();
            if (sample)
            {
                image.sprite = sample.sprite;
                image.type = sample.type;
                image.color = sample.color;
                image.material = sample.material;
                image.pixelsPerUnitMultiplier = sample.pixelsPerUnitMultiplier;
                image.fillCenter = sample.fillCenter;
            }
            else image.color = new Color(0,0,0,.5f);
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
            if (labelStyle)
            {
                if (labelStyle.fontStyle == FontStyle.Bold) t.fontStyle = FontStyles.Bold;
                t.color = labelStyle.color;
            }
            t.enableAutoSizing = true;
            t.fontSizeMin = 11;
            t.fontSizeMax = 17;
            t.alignment = center ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
            t.raycastTarget = false;
            t.richText = false;
            t.text = value;
            return t;
        }

        // Draw the edge from geometry rather than stretching the sprite's border.
        static void Frame(RectTransform r, Color ink)
        {
            var canvas = r.GetComponentInParent<Canvas>();
            float scale = canvas ? Mathf.Max(.1f,canvas.scaleFactor) : 1;
            float line = Mathf.Max(1,Mathf.Round(scale))/scale;
            ink.a = .35f;
            for (int i=0; i<4; i++)
            {
                var edge = Box(r,"Edge",0,0,1,1);
                Fill(edge);
                bool horizontal = i < 2;
                int axis = horizontal ? 1 : 0;
                var lo = edge.anchorMin;
                var hi = edge.anchorMax;
                lo[axis] = hi[axis] = i%2;
                edge.anchorMin = lo;
                edge.anchorMax = hi;
                edge.pivot = (lo+hi)*.5f;
                edge.sizeDelta = horizontal ? new Vector2(0,line) : new Vector2(line,-2*line);
                edge.anchoredPosition = Vector2.zero;
                var strip = edge.gameObject.AddComponent<Image>();
                strip.color = ink;
                strip.raycastTarget = false;
            }
        }

        void Click(string text, float x, float y, float w, float h, Action run, float maxWidth = 94, float cellWidth = 1, bool active = false)
        {
            // Center a compact control in each cell even on wide or high-DPI canvases.
            if (layoutSize.x > 0 && layoutSize.y > 0)
            {
                // Box subtracts padding after layout. Scale only the visible surface.
                float compactWidth = Mathf.Min(w*layoutSize.x-6,maxWidth);
                float compactHeight = Mathf.Min(.06f*layoutSize.y,Mathf.Clamp(h*layoutSize.y,25,32))-4;
                float width = Mathf.Min(cellWidth,(compactWidth*ButtonScale+6)/layoutSize.x);
                float height = Mathf.Min(.064f,(compactHeight*ButtonScale+4)/layoutSize.y);
                if (h == RowHeight) height = Mathf.Min(height,.056f);
                x += (w-width)*.5f;
                y += (h-height)*.5f;
                w = width;
                h = height;
            }
            var r = Box(body,text,x,y,w,h);
            var bg = Surface(r,buttonStyle.targetGraphic as Image);
            if (bg.sprite && bg.sprite.border != Vector4.zero) bg.type = Image.Type.Sliced;
            var b = r.gameObject.AddComponent<Button>();
            b.targetGraphic = bg;
            b.colors = buttonStyle.colors;
            b.spriteState = buttonStyle.spriteState;
            if (buttonStyle.transition != Selectable.Transition.Animation) b.transition = buttonStyle.transition;
            var tmp = buttonStyle.GetComponentInChildren<TMP_Text>(true);
            var sample = buttonStyle.GetComponentInChildren<Text>(true);
            var ink = tmp ? tmp.color : sample ? sample.color : Color.white;
            Frame(r,ink);
            var caption = Caption(r,text,0,0,1,1,true);
            caption.color = ink;
            if (active) caption.fontStyle = FontStyles.Bold | FontStyles.Underline;
            caption.fontSizeMax = 18;
            caption.rectTransform.offsetMin = new Vector2(3,0);
            caption.rectTransform.offsetMax = new Vector2(-3,0);
            b.onClick.AddListener(delegate { if (!dirty && page) { run(); dirty = true; } });
        }

        void BuildPage(RectTransform root)
        {
            for (int i = root.childCount-1; i >= 0; --i) Destroy(root.GetChild(i).gameObject);
            PrepareFont();
            if (panelStyle && !root.GetComponent<Image>()) Surface(root,panelStyle).raycastTarget = false;
            Caption(root,"HOTAS",.04f,.012f,.28f,.05f);
            Caption(root,"Search",.47f,.012f,.12f,.05f,true);
            var search = Box(root,"Search",.59f,.012f,.37f,.05f);
            var bg = Surface(search,fieldStyle ? fieldStyle : buttonStyle.targetGraphic as Image);
            search.gameObject.SetActive(false);
            Frame(search,labelStyle ? labelStyle.color : Color.white);
            var viewport = Box(search,"Viewport",.01f,0,.98f,1);
            viewport.gameObject.AddComponent<RectMask2D>();
            var text = Caption(viewport,"",0,0,1,1);
            Fill(text.rectTransform);
            text.enableAutoSizing = false;
            text.fontSize = 16;
            var input = search.gameObject.AddComponent<TMP_InputField>();
            searchInput = input;
            input.textViewport = viewport;
            input.targetGraphic = bg;
            input.colors = buttonStyle.colors;
            input.textComponent = text;
            input.pointSize = 16;
            input.richText = false;
            input.text = filter;
            input.onValueChanged.AddListener(s => { filter = s; scrollTop = 0; dirty = true; });
            search.gameObject.SetActive(true);
            body = Box(root,"Bindings",.04f,.075f,.92f,.91f);
        }

        void RefreshPage()
        {
            if (layoutSize != body.rect.size) { layoutSize = body.rect.size; dirty = true; }
            if (dirty)
            {
                dirty = false;
                live.Clear();
                for (int i = body.childCount-1; i >= 0; --i)
                {
                    var child = body.GetChild(i).gameObject;
                    child.SetActive(false);
                    Destroy(child);
                }
                if (stick == null) Caption(body,"No joystick assigned. Add a controller in Controls.",0,0,1,.15f);
                else if (listening) CaptureView();
                else Browse();
            }
            foreach (var update in live) update();
        }

        void CaptureView()
        {
            Caption(body,stick.name + "   /   " + (direct >= 0 ? Names[direct] : target.name),0,.02f,1,.1f);
            Click("Cancel",.29f,.74f,.16f,.055f,Cancel);
            if (candidate < 0)
            {
                var t = Caption(body,"",0,.23f,1,.14f,true);
                live.Add(() => t.text = (axis ? "Move an axis" : "Press a joystick button") +
                    "   (" + Mathf.CeilToInt(deadline-Time.unscaledTime) + " s)");
                return;
            }
            Caption(body,Label(candidate),0,.17f,1,.1f,true);
            if (axis)
            {
                var reading = Caption(body,"",.1f,.3f,.4f,.1f,true);
                live.Add(() => reading.text = "Live: " + (stick.GetAxisById(candidate)*(invert ? -1 : 1)).ToString("F2"));
                Click(invert ? "Inverted" : "Invert",.52f,.322f,.16f,.055f,() => invert = !invert);
            }
            if (conflicts.Length > 0)
                Caption(body,"Already used by: " + conflicts + ". Native bindings stay. Duplicate direct buttons move.",
                    .02f,.43f,.96f,.24f).color = new Color(1,.77f,.43f);
            Click(conflicts.Length == 0 ? "Apply" : "Apply anyway",.53f,.74f,.2f,.055f,Apply,120);
        }

        // The six tabs define the column centers for the controls below them.
        static float Column { get { return 1f / Categories.Length; } }

        void Cell(int column, float y, string text, Action run)
        {
            Click(text,column*Column,y,Column,RowHeight,run,108,Column);
        }

        void Browse()
        {
            var sticks = Pilot.controllers.Joysticks;
            Click("Device " + (sticks.IndexOf(stick)+1) + "/" + sticks.Count + "    " + stick.name + "   >",
                0,.006f,.5f,.055f,() => Select(sticks[(sticks.IndexOf(stick)+1)%sticks.Count]),340,.5f);
            if (map != null)
                Click(ReInput.mapping.GetMapCategory(map.categoryId).name + " / " + map.layoutId +
                    (map.enabled ? "   active" : "   inactive") + "   >",.5f,.006f,.5f,.055f,delegate {
                    var maps = Maps;
                    map = maps[(maps.IndexOf(map)+1)%maps.Count];
                    scrollTop = 0;
                },340,.5f);
            for (int i = 0; i < Categories.Length; i++)
            {
                int group = i;
                Click(Categories[i],Column*i,.078f,Column,.055f,delegate {
                    category = group;
                    scrollTop = 0;
                    filter = "";
                    searchInput.SetTextWithoutNotify("");
                },108,Column,category == i && filter.Length == 0);
            }
            Caption(body,failed ? "Direct controls unavailable. See BepInEx log." :
                filter.Length > 0 ? "Searching all categories" :
                map == null ? "No controller map. Configure it in Controls." : status,0,.14f,1,.048f);
            var rows = new List<Action<float>>();
            for (int i=0; i<(cno == null ? 3 : Names.Length) && !failed; i++)
            {
                int slot = i;
                if ((category == 0 || filter.Length > 0) && Match(Names[i])) rows.Add(y => DirectRow(slot,y));
            }
            if (map != null) foreach (var item in ReInput.mapping.UserAssignableActions)
            {
                var action = item;
                if (filter.Length == 0 ? Group(action.name) != category : !Match(action.name)) continue;
                int start = rows.Count;
                foreach (var binding in map.AllMaps)
                {
                    var e = binding;
                    if (e.actionId == action.id) rows.Add(y => GameRow(action,e,y));
                }
                if (start == rows.Count) rows.Add(y => GameRow(action,null,y));
            }
            int last = Math.Max(0,(rows.Count-1)/Capacity)*Capacity;
            scrollTop = Math.Min(scrollTop,last);
            float step = Mathf.Clamp(42f/Mathf.Max(1,layoutSize.y),.042f,.060f);
            for (int i=0; i<Capacity && i+scrollTop<rows.Count; i++)
                rows[i+scrollTop](.2f+step*i);
            if (last == 0 && rows.Count > 0) return;
            if (scrollTop > 0) Cell(1,.93f,"< Previous",() => scrollTop -= Capacity);
            Caption(body,rows.Count == 0 ? "No matches" : "Page " + (1+scrollTop/Capacity) + " / " + (1+last/Capacity),
                2*Column,.93f,2*Column,RowHeight,true);
            if (scrollTop < last) Cell(4,.93f,"Next >",() => scrollTop += Capacity);
        }

        void DirectRow(int slot, float y)
        {
            var entry = Buttons(stick)[slot];
            var mode = tapModes[stick][slot];
            int id = entry.Value;
            Caption(body,Names[slot],0,y,2*Column,RowHeight);
            Cell(2,y,id < 0 ? "Unbound" : "Rebind",() => StartCapture(null,slot));
            Cell(4,y,mode.Value ? "Tap" : "Hold",delegate {
                mode.Value = !mode.Value;
                status = Names[slot] + (mode.Value ? ": one short pulse per press." : ": deploy while held.");
            });
            if (id < 0) return;
            string name = Label(id);
            var state = Caption(body,name,3*Column,y,Column,RowHeight,true);
            live.Add(() => state.text = stick.GetButtonIndexById(id)>=0 && stick.GetButtonById(id) ? name+"  ON" : name);
            Cell(5,y,"Remove",() => { entry.Value = -1; status = Names[slot] + " removed."; });
        }

        void GameRow(InputAction action, ActionElementMap e, float y)
        {
            Caption(body,action.name,0,y,2*Column,RowHeight);
            Cell(2,y,action.type == InputActionType.Axis ? "+ Axis" : "+ Button",() => StartCapture(action,-1));
            if (e == null) return;
            var value = Caption(body,"",3*Column,y,Column,RowHeight,true);
            bool analog = e.elementType == ControllerElementType.Axis;
            string name = e.elementIdentifierName;
            live.Add(() => value.text = name + (analog ? "  " + stick.GetAxisById(e.elementIdentifierId).ToString("F2") :
                stick.GetButtonById(e.elementIdentifierId) ? "  ON" : ""));
            if (analog) Cell(4,y,e.invert ? "Inverted" : "Invert",delegate { e.invert = !e.invert; SaveMap(); });
            Cell(5,y,"Remove",delegate { if (map.DeleteElementMap(e.id)) SaveMap(); });
        }
    }
}
