using System;
using System.Collections.Generic;
using Rewired;
using TMPro;
using UnityEngine;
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
        Button buttonStyle;
        Image fieldStyle, panelStyle;
        bool dirty;
        int scrollTop;
        const int Capacity = 12;
        const float RowHeight = .046f;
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

        Text Caption(Transform parent, string value, float x, float y, float w, float h, bool center=false)
        {
            var t = Box(parent,"Label",x,y,w,h).gameObject.AddComponent<Text>();
            t.font = labelStyle && labelStyle.font ? labelStyle.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (labelStyle)
            {
                t.fontStyle = labelStyle.fontStyle;
                t.color = labelStyle.color;
                t.lineSpacing = labelStyle.lineSpacing;
            }
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 9;
            t.resizeTextMaxSize = labelStyle ? Mathf.Clamp(labelStyle.fontSize,12,16) : 16;
            t.alignment = center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            t.raycastTarget = false;
            t.supportRichText = false;
            t.text = value;
            return t;
        }

        void Click(string text, float x, float y, float w, float h, Action run, float maxWidth = 94)
        {
            // Center a compact control in each cell even on wide or high-DPI canvases.
            if (layoutSize.x > 0 && layoutSize.y > 0)
            {
                float width = Mathf.Min(w,(maxWidth+6)/layoutSize.x);
                float height = Mathf.Min(.06f,Mathf.Clamp(h*layoutSize.y,25,32)/layoutSize.y);
                x += (w-width)*.5f;
                y += (h-height)*.5f;
                w = width;
                h = height;
            }
            var r = Box(body,text,x,y,w,h);
            var bg = Surface(r,buttonStyle.targetGraphic as Image);
            var b = r.gameObject.AddComponent<Button>();
            b.targetGraphic = bg;
            b.colors = buttonStyle.colors;
            b.spriteState = buttonStyle.spriteState;
            if (buttonStyle.transition != Selectable.Transition.Animation) b.transition = buttonStyle.transition;
            var tmp = buttonStyle.GetComponentInChildren<TMP_Text>(true);
            if (tmp && tmp.font)
            {
                var caption = Box(r,"Label",0,0,1,1).gameObject.AddComponent<TextMeshProUGUI>();
                caption.font = tmp.font;
                caption.fontSharedMaterial = tmp.fontSharedMaterial;
                caption.fontStyle = tmp.fontStyle;
                caption.color = tmp.color;
                caption.alignment = TextAlignmentOptions.Center;
                caption.raycastTarget = false;
                caption.richText = false;
                caption.enableAutoSizing = true;
                caption.fontSizeMin = 9;
                caption.fontSizeMax = Mathf.Clamp(tmp.fontSize,12,15);
                caption.text = text;
            }
            else
            {
                var caption = Caption(r,text,0,0,1,1,true);
                var sample = buttonStyle.GetComponentInChildren<Text>(true);
                if (sample && sample.font)
                {
                    caption.font = sample.font;
                    caption.fontStyle = sample.fontStyle;
                    caption.color = sample.color;
                    caption.resizeTextMaxSize = Mathf.Clamp(sample.fontSize,12,15);
                }
            }
            b.onClick.AddListener(delegate { if (!dirty && page) { run(); dirty = true; } });
        }

        void BuildPage(RectTransform root)
        {
            for (int i = root.childCount-1; i >= 0; --i) Destroy(root.GetChild(i).gameObject);
            if (panelStyle && !root.GetComponent<Image>()) Surface(root,panelStyle).raycastTarget = false;
            Caption(root,"HOTAS",.04f,.012f,.28f,.05f);
            Caption(root,"Search",.47f,.012f,.12f,.05f,true);
            var search = Box(root,"Search",.59f,.012f,.37f,.05f);
            var bg = Surface(search,fieldStyle ? fieldStyle : buttonStyle.targetGraphic as Image);
            var text = Caption(search,"",.02f,0,.96f,1);
            text.resizeTextForBestFit = false;
            text.fontSize = 14;
            var input = search.gameObject.AddComponent<InputField>();
            input.targetGraphic = bg;
            input.colors = buttonStyle.colors;
            input.textComponent = text;
            input.text = filter;
            input.onValueChanged.AddListener(s => { filter = s; scrollTop = 0; dirty = true; });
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
            Click("Cancel",.32f,.74f,.16f,.055f,Cancel);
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
            Click(conflicts.Length == 0 ? "Apply" : "Apply anyway",.50f,.74f,.2f,.055f,Apply,120);
        }

        void Browse()
        {
            var sticks = Pilot.controllers.Joysticks;
            Click("Device " + (sticks.IndexOf(stick)+1) + "/" + sticks.Count + "    " + stick.name + "   >",
                0,0,.48f,.055f,() => Select(sticks[(sticks.IndexOf(stick)+1)%sticks.Count]),340);
            if (map != null)
                Click(ReInput.mapping.GetMapCategory(map.categoryId).name + " / " + map.layoutId +
                    (map.enabled ? "   active" : "   inactive") + "   >",.54f,0,.4f,.055f,delegate {
                    var maps = Maps;
                    map = maps[(maps.IndexOf(map)+1)%maps.Count];
                    scrollTop = 0;
                },270);
            Caption(body,failed ? "Direct controls unavailable. See BepInEx log." :
                map == null ? "No controller map. Configure it in Controls." : status,0,.062f,1,.05f);
            var rows = new List<Action<float>>();
            for (int i=0; i<(cno == null ? 3 : Names.Length) && !failed; i++)
            {
                int slot = i;
                if (Match(Names[i])) rows.Add(y => DirectRow(slot,y));
            }
            if (map != null) foreach (var item in ReInput.mapping.UserAssignableActions)
            {
                var action = item;
                if (!Match(action.name)) continue;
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
            for (int i=0; i<Capacity && i+scrollTop<rows.Count; i++)
                rows[i+scrollTop](.135f+.065f*i);
            if (scrollTop > 0) Click("< Previous",.23f,.93f,.17f,.055f,() => scrollTop -= Capacity);
            Caption(body,rows.Count == 0 ? "No matches" : "Page " + (1+scrollTop/Capacity) + " / " + (1+last/Capacity),
                .4f,.93f,.2f,.055f,true);
            if (scrollTop < last) Click("Next >",.6f,.93f,.17f,.055f,() => scrollTop += Capacity);
        }

        void DirectRow(int slot, float y)
        {
            var entry = Buttons(stick)[slot];
            int id = entry.Value;
            Caption(body,Names[slot] + " (hold)",0,y,.32f,RowHeight);
            Click(Label(id),.32f,y,.25f,RowHeight,() => StartCapture(null,slot),178);
            if (id < 0) return;
            var state = Caption(body,"",.58f,y,.11f,RowHeight,true);
            live.Add(() => state.text = stick.GetButtonIndexById(id)>=0 && stick.GetButtonById(id) ? "ON" : "");
            Click("Remove",.87f,y,.13f,RowHeight,() => { entry.Value = -1; status = Names[slot] + " removed."; },78);
        }

        void GameRow(InputAction action, ActionElementMap e, float y)
        {
            Caption(body,action.name,0,y,.32f,RowHeight);
            Click(action.type == InputActionType.Axis ? "+ Axis" : "+ Button",.32f,y,.13f,RowHeight,() => StartCapture(action,-1),80);
            if (e == null) return;
            var value = Caption(body,"",.45f,y,.28f,RowHeight,true);
            bool analog = e.elementType == ControllerElementType.Axis;
            string name = e.elementIdentifierName;
            live.Add(() => value.text = name + (analog ? "  " + stick.GetAxisById(e.elementIdentifierId).ToString("F2") :
                stick.GetButtonById(e.elementIdentifierId) ? "  ON" : ""));
            if (analog) Click(e.invert ? "Inverted" : "Invert",.73f,y,.13f,RowHeight,delegate { e.invert = !e.invert; SaveMap(); },78);
            Click("Remove",.87f,y,.13f,RowHeight,delegate { if (map.DeleteElementMap(e.id)) SaveMap(); },78);
        }
    }
}
