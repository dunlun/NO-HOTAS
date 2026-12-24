using System;
using System.Collections.Generic;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        int deviceCount;

        void Heading(Transform parent, string title, float x, float y, float width, float height, bool center=false)
        {
            var t = Caption(parent,title,x,y,width,height,center);
            t.font = headingFace;
            t.fontSizeMax = HeadingSize;
            t.fontSize = HeadingSize;
            t.fontStyle = FontStyles.Bold;
            t.characterSpacing = 1;
        }

        TextMeshProUGUI ButtonCell(Transform parent, string title, float x, float y, float width,
            float height, Action run, bool selected=false)
        {
            var cell = Box(parent,"Button",x,y,width,height);
            // Configure the full idle state before Unity's first Selectable.OnEnable.
            // Even a reset to an untinted graphic cannot draw brighter than hover.
            cell.gameObject.SetActive(false);
            const float hover = .62f;
            var bg = RoundedSurface(cell,hover);
            var b = cell.gameObject.AddComponent<Button>();
            b.targetGraphic = bg;
            var colors = b.colors;
            float idle = (selected ? .30f : .46f)/hover;
            colors.normalColor = new Color(idle,idle,idle);
            colors.highlightedColor = Color.white;
            colors.selectedColor = colors.normalColor;
            colors.pressedColor = new Color(.42f,.42f,.42f);
            colors.fadeDuration = 0;
            b.colors = colors;
            b.onClick.AddListener(delegate {
                if (!page || dirty) return;
                run();
                dirty = true;
            });
            var label = Caption(cell,title,0,0,1,1,true);
            label.font = buttonFace;
            cell.gameObject.SetActive(true);
            return label;
        }

        void BuildPage(RectTransform root)
        {
            for (int i=root.childCount-1; i>=0; i--) Destroy(root.GetChild(i).gameObject);
            PrepareFont();
            Surface(root,.21f);
            list = null;
            ButtonCell(root,"Done",.02f,.02f,.14f,.06f,delegate {
                var menu = page.GetComponentInParent<SettingsMenu>();
                if (menu && controlsTab) menu.OpenMenu(controlsTab);
            });
            Heading(root,"HOTAS",.17f,.02f,.23f,.06f);
            Heading(root,"Search",.55f,.02f,.10f,.06f,true);
            var search = Box(root,"Search",.65f,.02f,.33f,.06f);
            search.gameObject.SetActive(false);
            var bg = RoundedSurface(search,.30f);
            var viewport = Box(search,"Viewport",.01f,0,.98f,1);
            viewport.gameObject.AddComponent<RectMask2D>();
            var text = Caption(viewport,"",0,0,1,1);
            Fill(text.rectTransform);
            text.enableAutoSizing = false;
            text.fontSize = BodySize;
            searchInput = search.gameObject.AddComponent<TMP_InputField>();
            searchInput.textViewport = viewport;
            searchInput.targetGraphic = bg;
            searchInput.textComponent = text;
            searchInput.pointSize = BodySize;
            searchInput.richText = false;
            searchInput.onValueChanged.AddListener(s => { filter=s; scrollTop=0; dirty=true; });
            search.gameObject.SetActive(true);
            body = Box(root,"Bindings",.018f,.085f,.964f,.905f);
        }

        void RefreshPage()
        {
            int count = available.Count;
            if (layoutSize != body.rect.size || deviceCount != count)
            {
                layoutSize = body.rect.size;
                deviceCount = count;
                dirty = true;
            }
            if (dirty)
            {
                dirty = false;
                live.Clear();
                if (list) list.StopMovement();
                list = null;
                for (int i=body.childCount-1; i>=0; i--)
                {
                    var child = body.GetChild(i).gameObject;
                    child.SetActive(false);
                    Destroy(child);
                }
                searchInput.interactable = !listening;
                if (editing == null) Heading(body,"Waiting for input devices...",0,0,1,.09f);
                else if (listening) CaptureView();
                else Browse();
            }
            else if (list) scrollTop = Mathf.Max(0,list.content.anchoredPosition.y);
            foreach (var update in live) update();
        }

        void CaptureView()
        {
            Heading(body,"Editing:  " + editing.name,0,0,1,.06f);
            Heading(body,direct>=0 ? Names[direct] : target.name,0,.12f,1,.07f);
            if (editing is Keyboard && direct>AirbrakeSlot)
                Caption(body,"Additional key. The mod's own shortcut stays active: "+modKeys[direct-AirbrakeSlot-1],
                    0,.61f,1,.07f);
            ButtonCell(body,"Cancel",0,.82f,.17f,.07f,Cancel);
            if (candidate<0)
            {
                if (editing is Mouse)
                {
                    if (target!=null && target.type==InputActionType.Axis && replacing==null)
                    {
                        ButtonCell(body,"Axis",0,.20f,.2f,.07f,() => axis=true,axis);
                        ButtonCell(body,"Button",.21f,.20f,.2f,.07f,() => axis=false,!axis);
                    }
                    var elements = axis ? Analog.AxisElementIdentifiers : editing.ButtonElementIdentifiers;
                    for (int i=0; i<elements.Count; i++)
                    {
                        var element = elements[i];
                        ButtonCell(body,element.name,(i%4)*.245f,.30f+(i/4)*.08f,.245f,.075f,
                            delegate { candidate=element.id; CheckCandidate(); });
                    }
                    return;
                }
                var message = Caption(body,"",0,.21f,1,.07f);
                live.Add(() => message.text = (editing is Keyboard ? (direct<0 ? "Press a key or shortcut" : "Press a single key") :
                    axis ? "Move an axis" : "Press a controller button") +
                    "   (" + Mathf.CeilToInt(deadline-Time.unscaledTime) + " s)");
                return;
            }
            Caption(body,editing is Keyboard ? Keyboard.GetKeyName(((Keyboard)editing).GetKeyCodeById(candidate),modifiers)
                : Label(editing,candidate),0,.21f,.45f,.07f);
            if (axis)
            {
                var reading = Caption(body,"",.46f,.21f,.16f,.07f,true);
                live.Add(() => reading.text = (Analog.GetAxisById(candidate)*(invert ? -1 : 1)).ToString("F2"));
                ButtonCell(body,invert ? "Inverted" : "Invert",.63f,.21f,.16f,.07f,() => invert=!invert,invert);
            }
            else if (target!=null && target.type==InputActionType.Axis)
            {
                ButtonCell(body,"Negative (-)",.46f,.21f,.2f,.07f,() => direction=Pole.Negative,direction==Pole.Negative);
                ButtonCell(body,"Positive (+)",.67f,.21f,.2f,.07f,() => direction=Pole.Positive,direction==Pole.Positive);
            }
            if (conflicts.Length>0)
                Caption(body,"Already used by: " + conflicts + (direct>=0 ? ". Duplicate direct buttons move." : ". Existing uses of this input stay assigned."),
                    0,.31f,1,.13f).color = new Color(1,.8f,.55f);
            ButtonCell(body,conflicts.Length==0 ? "Apply" : "Apply anyway",.18f,.82f,.22f,.07f,Apply);
        }

        readonly List<Controller> comparison = new List<Controller>();
        static string DeviceName(Controller device)
        {
            return device is Keyboard ? "Keyboard" : device is Mouse ? "Mouse" : device.name;
        }

        void Browse()
        {
            Heading(body,"Editing:  " + DeviceName(editing),0,0,.49f,.048f);
            Heading(body,"Input devices:",.51f,0,.49f,.048f);
            if (map != null)
                ButtonCell(body,ReInput.mapping.GetMapCategory(map.categoryId).name + " / " + map.layoutId +
                    (map.enabled ? "   active" : "   inactive") + "   >",0,.05f,.31f,.063f,delegate {
                    var maps = Maps;
                    map = maps[(maps.IndexOf(map)+1)%maps.Count];
                    scrollTop = 0;
                });
            if (available.Count>3)
                ButtonCell(body,"Next device",.32f,.05f,.17f,.063f,() => Select(available[(available.IndexOf(editing)+1)%available.Count]));
            float width = .49f/Mathf.Min(3,available.Count);
            comparison.Clear();
            for (int i=0; i<Math.Min(available.Count,3); i++)
            {
                var device = i==2 && editing is Joystick ? editing : available[i];
                ButtonCell(body,DeviceName(device),.51f+i*width,.05f,Mathf.Min(.27f,width),.063f,
                    () => Select(device),device==editing);
                if (device!=editing) comparison.Add(device);
            }
            Heading(body,"Categories:",0,.12f,.25f,.046f);
            Caption(body,failed ? "Direct controls unavailable. See BepInEx log." :
                filter.Length>0 ? "Searching all categories" :
                map==null ? "No controller map. Configure it in Controls." : status,.26f,.12f,.74f,.046f);
            for (int i=0; i<Categories.Length; i++)
            {
                int group = i;
                float step = 1f / Categories.Length;
                ButtonCell(body,Categories[i],i*step,.17f,step,.064f,delegate {
                    category = group;
                    scrollTop = 0;
                    filter = "";
                    searchInput.SetTextWithoutNotify("");
                },category==i && filter.Length==0);
            }
            Heading(body,"Actions",0,.244f,.26f,.055f);
            for (int i=0; i<comparison.Count; i++)
                Heading(body,DeviceName(comparison[i]),.26f+i*.33f/comparison.Count,.244f,.33f/comparison.Count,.055f,true);
            Heading(body,DeviceName(editing),.59f,.244f,.20f,.055f,true);
            Heading(body,"Options",.79f,.244f,.18f,.055f,true);
            var rows = new List<Action<RectTransform>>();
            if (filter.Length==0)
                rows.Add(r => Heading(r,category==0 ? "Countermeasures" : Categories[category]+" Controls",0,0,1,1));
            if (airbrakesReady && (category==1 || filter.Length>0) && Match(Names[AirbrakeSlot]))
                rows.Add(r => DirectRow(r,AirbrakeSlot));
            if (category==6 || filter.Length>0)
                for (int i=AirbrakeSlot+1; i<Names.Count; i++)
                {
                    int slot = i;
                    if (Match(Names[i])) rows.Add(r => DirectRow(r,slot));
                }
            for (int i=0; i<(cno==null ? 3 : AirbrakeSlot) && !failed; i++)
            {
                int slot = i;
                if ((category==0 || filter.Length>0) && Match(Names[i])) rows.Add(r => DirectRow(r,slot));
            }
            var other = comparison.ConvertAll(References);
            if (map != null) foreach (var item in ReInput.mapping.UserAssignableActions)
            {
                var action = item;
                if (filter.Length==0 ? Group(action.name)!=category : !Match(action.name)) continue;
                int start = rows.Count;
                foreach (var binding in map.AllMaps)
                {
                    var e = binding;
                    if (e.actionId==action.id) rows.Add(r => GameRow(r,action,e,other));
                }
                if (start==rows.Count) rows.Add(r => GameRow(r,action,null,other));
            }
            if (rows.Count==0) Caption(body,"No matches",0,.32f,1,.08f);
            else Table(rows);
        }

        Dictionary<int,string> References(Controller controller)
        {
            var values = new Dictionary<int,string>();
            if (controller==null) return values;
            foreach (var m in Pilot.controllers.maps.GetMaps(controller))
            {
                if (map!=null && (m.categoryId!=map.categoryId || !m.enabled)) continue;
                foreach (var e in m.AllMaps)
                {
                    string old;
                    string name = BindingName(controller,e);
                    if (!values.TryGetValue(e.actionId,out old)) values[e.actionId] = name;
                    else if (old!=name) values[e.actionId] = old+"  /  "+name;
                }
            }
            return values;
        }

        void Table(List<Action<RectTransform>> rows)
        {
            var view = Box(body,"Actions",0,.30f,.97f,.69f);
            Surface(view,.21f);
            view.gameObject.AddComponent<RectMask2D>();
            var content = Box(view,"Rows",0,0,1,1);
            content.anchorMin = new Vector2(0,1);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(.5f,1);
            float pitch = Mathf.Clamp(layoutSize.y*.058f,34,52);
            float height = rows.Count*pitch;
            content.sizeDelta = new Vector2(0,height);
            scrollTop = Mathf.Clamp(scrollTop,0,Mathf.Max(0,height-view.rect.height));
            content.anchoredPosition = new Vector2(0,scrollTop);
            for (int i=0; i<rows.Count; i++)
            {
                var row = Box(content,"Row",0,(float)i/rows.Count,1,1f/rows.Count);
                row.offsetMin = row.offsetMax = Vector2.zero;
                rows[i](row);
            }
            list = view.gameObject.AddComponent<ScrollRect>();
            list.viewport = view;
            list.content = content;
            list.horizontal = false;
            list.movementType = ScrollRect.MovementType.Clamped;
            list.scrollSensitivity = pitch*2;
            if (height<=view.rect.height) return;
            var track = Box(body,"Scroll",.97f,.30f,.03f,.69f);
            Surface(track,.16f);
            var handle = Box(track,"Handle",0,0,1,1);
            Fill(handle);
            var graphic = RoundedSurface(handle,.49f);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.handleRect = handle;
            bar.targetGraphic = graphic;
            list.verticalScrollbar = bar;
        }

        void ReferenceCell(RectTransform row, string value, float x, float w)
        {
            var cell = Box(row,"Reference",x,0,w,1);
            RoundedSurface(cell,.295f);
            if (String.IsNullOrEmpty(value)) return;
            if (value.Length<=4)
            {
                var cap = Box(cell,"Key",0,0,1,1);
                cap.anchorMin = cap.anchorMax = new Vector2(.5f,.5f);
                cap.anchoredPosition = Vector2.zero;
                cap.sizeDelta = new Vector2(24+value.Length*10,Mathf.Clamp(cell.rect.height-6,18,34));
                RoundedSurface(cap,.19f);
                Caption(cap,value,0,0,1,1,true);
            }
            else Caption(cell,value,0,0,1,1,true);
        }

        void DirectRow(RectTransform r, int slot)
        {
            Buttons(editing);
            var mode = tapModes[editing][slot];
            int id = DirectId(editing,slot);
            Caption(r,Names[slot],0,0,.268f,1);
            for (int i=0; i<comparison.Count; i++)
            {
                var other = comparison[i];
                int button = DirectId(other,slot);
                string text = button<0 ? "" : Label(other,button);
                if (other is Keyboard && slot>AirbrakeSlot) text = modKeys[slot-AirbrakeSlot-1]+(text=="" ? "" : " / "+text);
                ReferenceCell(r,text,.268f+i*.34f/comparison.Count,.34f/comparison.Count);
            }
            string name = Label(editing,id);
            var state = ButtonCell(r,name,.608f,0,.206f,1,() => StartCapture(null,slot));
            if (slot>=AirbrakeSlot) ReferenceCell(r,slot==AirbrakeSlot || slot==rangeSlot ? "Hold" : "Tap",.814f,.09f);
            else ButtonCell(r,mode.Value ? "Tap" : "Hold",.814f,0,.09f,1,delegate {
                mode.Value = !mode.Value;
                status = Names[slot] + (mode.Value ? ": one short pulse per press." : ": deploy while held.");
            });
            if (id<0) return;
            live.Add(() => state.text = editing.GetButtonIndexById(id)>=0 && editing.GetButtonById(id) ? name+"  ON" : name);
            ButtonCell(r,"Remove",.904f,0,.096f,1,() => { AssignDirect(slot,-1); status=Names[slot]+" removed."; });
        }

        static string BindingName(Controller device,ActionElementMap e)
        {
            string name = device is Keyboard ? Keyboard.GetKeyName(e.keyCode,e.modifierKeyFlags) : e.elementIdentifierName;
            var action = ReInput.mapping.GetAction(e.actionId);
            if (action!=null && action.type==InputActionType.Axis && e.elementType==ControllerElementType.Button)
                name += e.axisContribution==Pole.Negative ? " (-)" : " (+)";
            return name;
        }

        void GameRow(RectTransform r, InputAction action, ActionElementMap e,
            List<Dictionary<int,string>> other)
        {
            Caption(r,action.name,0,0,.268f,1);
            for (int i=0; i<other.Count; i++)
            {
                string text;
                other[i].TryGetValue(action.id,out text);
                ReferenceCell(r,text,.268f+i*.34f/other.Count,.34f/other.Count);
            }
            if (e==null)
            {
                ButtonCell(r,editing is Keyboard ? "+ Key" : action.type==InputActionType.Axis ? "+ Axis" : "+ Button",.608f,0,.206f,1,
                    () => StartCapture(action,-1));
                return;
            }
            bool analog = e.elementType==ControllerElementType.Axis;
            string name = BindingName(editing,e);
            var value = ButtonCell(r,name,.608f,0,.165f,1,() => StartCapture(action,-1,e));
            live.Add(() => value.text = name + (analog ? "  "+Analog.GetAxisById(e.elementIdentifierId).ToString("F2") :
                editing.GetButtonById(e.elementIdentifierId) ? "  ON" : ""));
            ButtonCell(r,"+",.773f,0,.041f,1,() => StartCapture(action,-1));
            if (analog) ButtonCell(r,e.invert ? "Inverted" : "Invert",.814f,0,.09f,1,
                delegate { e.invert=!e.invert; SaveMap(); },e.invert);
            ButtonCell(r,"Remove",.904f,0,.096f,1,delegate { if (map.DeleteElementMap(e.id)) SaveMap(); });
        }
    }
}
