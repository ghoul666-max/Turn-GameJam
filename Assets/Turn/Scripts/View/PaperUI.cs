using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Turn.View
{
    /// <summary>
    /// 绘本纸片风格 UI 的公用小工具（11/28，标题页 / 武器选择页 / 升级·宝箱三选一共用）：配色、字体、贴图、按设计稿坐标摆放、纸片卡、键帽、操作提示条。
    /// 坐标约定和 Figma 设计稿一致：以父物体左上角为原点，x 向右、y 向下，单位 = 1920×1080 参考分辨率下的像素。
    /// 贴图在 Resources/UI（本次新加）和 Resources/HUD/Prims（HUD 用的白色基础形状，代码里着色）。
    /// </summary>
    public static class PaperUI
    {
        public static readonly Color Paper = Hex("F7EDD9");
        public static readonly Color Paper2 = Hex("EFE1C6");
        public static readonly Color Kraft = Hex("C9A57C");
        public static readonly Color Track = Hex("E2CFAE");
        public static readonly Color Ink = Hex("3B2A22");
        public static readonly Color Ink2 = Hex("7A6252");
        public static readonly Color Red = Hex("D2483B");
        public static readonly Color RedLight = Hex("F4D9D2");
        public static readonly Color Gold = Hex("EBB33F");
        public static readonly Color Gold2 = Hex("C99130");
        public static readonly Color Purple = Hex("8C62B9");
        public static readonly Color PurpleLight = Hex("CDB3E6");
        public static readonly Color Leather = Hex("5A3D2B");
        public static readonly Color Clear = new Color(0f, 0f, 0f, 0f);

        public const float RefW = 1920f;
        public const float RefH = 1080f;

        public static Color Hex(string hex)
        {
            Color c;
            return ColorUtility.TryParseHtmlString("#" + hex, out c) ? c : Color.magenta;
        }

        public static Color Alpha(Color c, float a) { return new Color(c.r, c.g, c.b, a); }

        // ---------------- 字体 ----------------
        private static Font _cn;
        private static Font _num;
        private static bool _numFallback;

        /// <summary>中文标题 / 正文：站酷快乐体（没有就用系统中文字体）。</summary>
        public static Font Cn
        {
            get
            {
                if (_cn == null)
                {
                    _cn = Resources.Load<Font>("HUD/Fonts/ZCOOLKuaiLe-Regular");
                    if (_cn == null) _cn = UIFont.Chinese;
                }
                return _cn;
            }
        }

        /// <summary>数字 / 英文：Fredoka SemiBold。</summary>
        public static Font Num
        {
            get
            {
                if (_num == null)
                {
                    _num = Resources.Load<Font>("HUD/Fonts/Fredoka-SemiBold");
                    if (_num == null)
                    {
                        _numFallback = true;
                        _num = Font.CreateDynamicFontFromOSFont(new[] { "Arial Rounded MT Bold", "Segoe UI Semibold", "Microsoft YaHei UI", "Arial" }, 32);
                    }
                }
                return _num;
            }
        }

        // ---------------- 贴图 ----------------
        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

        public static Sprite Load(string path)
        {
            Sprite s;
            if (Cache.TryGetValue(path, out s) && s != null) return s;
            s = Resources.Load<Sprite>(path);
            Cache[path] = s;
            return s;
        }

        /// <summary>HUD 的白色基础形状：card_fill / card_line / circle_fill / circle_line / circle_dash / pill_fill / pip_fill ...</summary>
        public static Sprite Prim(string name) { return Load("HUD/Prims/" + name); }

        /// <summary>本次新加的 UI 贴图：Prims/stitch、Prims/key_fill、Title/stage、Weapons/WaterGun ...</summary>
        public static Sprite UI(string path) { return Load("UI/" + path); }

        private static readonly Dictionary<string, Sprite[]> FrameCache = new Dictionary<string, Sprite[]>();

        /// <summary>读一组帧动画（Resources 下的文件夹，按文件名排序）。导入成 Sprite 的直接用；导入成 Texture 的现场建 Sprite。</summary>
        public static Sprite[] Frames(string folder)
        {
            Sprite[] frames;
            if (FrameCache.TryGetValue(folder, out frames) && frames != null && frames.Length > 0) return frames;
            frames = Resources.LoadAll<Sprite>(folder);
            if (frames != null && frames.Length > 1) System.Array.Sort(frames, (a, b) => string.CompareOrdinal(a.name, b.name));
            if (frames == null || frames.Length == 0)
            {
                Texture2D[] textures = Resources.LoadAll<Texture2D>(folder);
                var list = new List<Sprite>();
                if (textures != null)
                {
                    for (int i = 0; i < textures.Length; i++)
                    {
                        Texture2D t = textures[i];
                        if (t == null) continue;
                        Sprite s = Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
                        s.name = t.name;
                        list.Add(s);
                    }
                }
                    list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                frames = list.ToArray();
            }
            Array.Sort(frames, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
            FrameCache[folder] = frames;
            return frames;
        }

        // ---------------- 摆放 ----------------
        public static RectTransform Node(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent != null ? parent.gameObject.layer : 5;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>按设计稿坐标摆放：(x, y) = 左上角，相对父物体左上角。</summary>
        public static void Local(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, -y);
        }

        /// <summary>按设计稿坐标摆放，但轴心在中心（用来旋转 / 缩放）：(cx, cy) = 中心。</summary>
        public static void LocalCenter(RectTransform rt, float cx, float cy, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(cx, -cy);
        }

        /// <summary>铺满父物体，四边各留 (left, top, right, bottom) 像素。</summary>
        public static void Fill(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>
        /// 顶层分组：parent 必须是铺满屏幕的节点。按设计稿坐标摆，锚在屏幕的 (ax, ay) 点（ax 0 左 / 1 右，ay 1 顶 / 0 底），
        /// 窗口比例不是 16:9 时分组贴着那个角 / 边走，组内相对位置不变。
        /// </summary>
        public static RectTransform Group(Transform parent, string name, float x, float y, float w, float h, float ax, float ay)
        {
            RectTransform rt = Node(name, parent);
            rt.anchorMin = rt.anchorMax = new Vector2(ax, ay);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x - ax * RefW, -(y - (1f - ay) * RefH));
            return rt;
        }

        public static Image Img(Transform parent, string name, Sprite sprite, Color color, float x, float y, float w, float h, Image.Type type = Image.Type.Simple)
        {
            RectTransform rt = Node(name, parent);
            Local(rt, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            SetSprite(img, sprite, type);
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>铺满父物体的图（九宫格 / 平铺）。</summary>
        public static Image FillImg(Transform parent, string name, Sprite sprite, Color color, Image.Type type, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            RectTransform rt = Node(name, parent);
            Fill(rt, left, top, right, bottom);
            var img = rt.gameObject.AddComponent<Image>();
            SetSprite(img, sprite, type);
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static void SetSprite(Image img, Sprite sprite, Image.Type type)
        {
            img.sprite = sprite;
            if ((type == Image.Type.Sliced || type == Image.Type.Tiled) && sprite == null) type = Image.Type.Simple;
            if (type == Image.Type.Sliced && sprite.border == Vector4.zero) type = Image.Type.Simple;
            img.type = type;
            if (type == Image.Type.Tiled) img.fillCenter = true;
        }

        /// <summary>图标：以 (cx, cy) 为中心的正方形，保持比例。</summary>
        public static Image Icon(Transform parent, string name, Sprite sprite, float cx, float cy, float size)
        {
            Image img = Img(parent, name, sprite, Color.white, cx - size * 0.5f, cy - size * 0.5f, size, size);
            img.preserveAspect = true;
            if (sprite == null) img.enabled = false;
            return img;
        }

        public static Text Txt(Transform parent, string name, string content, int size, Color color, bool number, TextAnchor anchor, float x, float y, float w, float h)
        {
            RectTransform rt = Node(name, parent);
            Local(rt, x, y, w, h);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = number ? Num : Cn;
            t.fontStyle = number && _numFallback ? FontStyle.Bold : FontStyle.Normal;
            t.text = content;
            t.fontSize = size;
            t.color = color;
            t.alignment = anchor;
            t.supportRichText = true;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        /// <summary>多行正文：自动换行，放不下时缩小字号（最小 minSize）。</summary>
        public static Text Para(Transform parent, string name, string content, int size, int minSize, Color color, TextAnchor anchor, float x, float y, float w, float h)
        {
            Text t = Txt(parent, name, content, size, color, false, anchor, x, y, w, h);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.lineSpacing = 1.08f;
            t.resizeTextForBestFit = true;
            t.resizeTextMaxSize = size;
            t.resizeTextMinSize = Mathf.Min(size, minSize);
            return t;
        }

        /// <summary>纸片卡：牛皮纸投影（右下 3, 5）+ 纸面 + 描边。返回卡片节点。</summary>
        public static RectTransform Card(Transform parent, string name, float x, float y, float w, float h, Color fill, Color edge, bool shadow)
        {
            Image paper, line;
            return Card(parent, name, x, y, w, h, fill, edge, shadow, out paper, out line);
        }

        public static RectTransform Card(Transform parent, string name, float x, float y, float w, float h, Color fill, Color edge, bool shadow, out Image paper, out Image line)
        {
            RectTransform rt = Node(name, parent);
            Local(rt, x, y, w, h);
            if (shadow) Img(rt, "投影", Prim("card_fill"), Kraft, 3f, 5f, w, h, Image.Type.Sliced);
            paper = Img(rt, "纸面", Prim("card_fill"), fill, 0f, 0f, w, h, Image.Type.Sliced);
            line = Img(rt, "描边", Prim("card_line"), edge, 0f, 0f, w, h, Image.Type.Sliced);
            return rt;
        }

        /// <summary>圆形（手绘圆）：底色 + 描边。</summary>
        public static RectTransform Circle(Transform parent, string name, float cx, float cy, float d, Color fill, Color edge)
        {
            RectTransform rt = Node(name, parent);
            Local(rt, cx - d * 0.5f, cy - d * 0.5f, d, d);
            if (fill.a > 0f) Img(rt, "底", Prim("circle_fill"), fill, 0f, 0f, d, d);
            if (edge.a > 0f) Img(rt, "描边", Prim("circle_line"), edge, 0f, 0f, d, d);
            return rt;
        }

        // ---------------- 键帽 ----------------
        private static bool IsAscii(string s)
        {
            for (int i = 0; i < s.Length; i++) if (s[i] > 127) return false;
            return true;
        }

        /// <summary>键帽上的字：英文数字用 Fredoka，箭头等符号用系统中文字体（Fredoka / 站酷没有箭头）。</summary>
        private static Font KeyFont(string label) { return IsAscii(label) ? Num : UIFont.Chinese; }

        public static float KeyWidth(string label, float h)
        {
            if (label.Length <= 1) return Mathf.Max(h - 2f, 30f);
            float size = h * 0.5f;
            return Mathf.Round(label.Length * size * 0.62f + 22f);
        }

        /// <summary>键帽：dark = 墨色底纸色字（默认），否则浅纸底墨字。返回节点（宽 = KeyWidth）。</summary>
        public static RectTransform Keycap(Transform parent, string label, float x, float y, float h, bool dark, float w = -1f)
        {
            if (w <= 0f) w = KeyWidth(label, h);
            RectTransform rt = Node("按键 " + label, parent);
            Local(rt, x, y, w, h);
            Img(rt, "投影", UI("Prims/key_fill"), Kraft, 2f, 3f, w, h, Image.Type.Sliced);
            Img(rt, "底", UI("Prims/key_fill"), dark ? Ink : Paper2, 0f, 0f, w, h, Image.Type.Sliced);
            Img(rt, "描边", UI("Prims/key_line"), Ink, 0f, 0f, w, h, Image.Type.Sliced);
            Text t = Txt(rt, "字", label, Mathf.RoundToInt(h * (label.Length > 2 ? 0.46f : 0.52f)), dark ? Paper : Ink, true, TextAnchor.MiddleCenter, 0f, -1f, w, h);
            t.font = KeyFont(label);
            return rt;
        }

        /// <summary>
        /// 一行操作提示：tokens 里「[X]」是键帽，其余是文字（前后空格算间距）。整行以 cx 居中、顶边在 y。返回整行的宽度。
        /// dark = 深色底条（升级页），否则只是文字 + 墨色键帽（选择页）。
        /// </summary>
        public static float HintRow(Transform parent, string name, float cx, float y, float h, int size, string[] tokens, bool darkBar, float barWidth = 0f)
        {
            RectTransform row = Node(name, parent);
            Local(row, 0f, 0f, 0f, 0f);
            float keyH = Mathf.Round(h * 0.6f);
            // 先量宽度
            var widths = new float[tokens.Length];
            var probe = new List<Text>();
            float total = 0f;
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i];
                if (IsKey(tok)) widths[i] = KeyWidth(tok.Substring(1, tok.Length - 2), keyH) + 6f;
                else
                {
                    Text t = Txt(row, "字", tok, size, darkBar ? Paper : Ink2, false, TextAnchor.MiddleLeft, 0f, 0f, 10f, h);
                    widths[i] = t.preferredWidth + 4f;
                    probe.Add(t);
                }
                total += widths[i];
            }
            if (darkBar)
            {
                float bw = Mathf.Max(barWidth, total + 60f);
                RectTransform bar = Node("底条", row);
                Local(bar, cx - bw * 0.5f, y, bw, h);
                bar.SetAsFirstSibling();
                Img(bar, "底", Prim("card_fill"), Alpha(Ink, 0.92f), 0f, 0f, bw, h, Image.Type.Sliced);
                Img(bar, "描边", Prim("card_line"), Kraft, 0f, 0f, bw, h, Image.Type.Sliced);
            }
            float x = cx - total * 0.5f;
            int p = 0;
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i];
                if (IsKey(tok))
                {
                    Keycap(row, tok.Substring(1, tok.Length - 2), x + 2f, y + (h - keyH) * 0.5f, keyH, !darkBar);
                }
                else
                {
                    Text t = probe[p++];
                    Local(t.rectTransform, x, y, widths[i], h);
                }
                x += widths[i];
            }
            return total;
        }

        private static bool IsKey(string tok) { return tok.Length >= 3 && tok[0] == '[' && tok[tok.Length - 1] == ']'; }

        // ---------------- 点击 ----------------
        /// <summary>给一张图加点击（不带方向键导航，方向键统一由 GameManager 处理）。tint = 悬停时略微提亮。</summary>
        public static Button Click(Image target, Action onClick, bool tint = true)
        {
            target.raycastTarget = true;
            var button = target.gameObject.AddComponent<Button>();
            button.targetGraphic = target;
            if (tint)
            {
                ColorBlock colors = button.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1.06f, 1.06f, 1.06f, 1f);
                colors.selectedColor = Color.white;
                colors.pressedColor = new Color(0.88f, 0.88f, 0.88f, 1f);
                colors.disabledColor = Color.white;
                button.colors = colors;
            }
            else button.transition = Selectable.Transition.None;
            Navigation nav = button.navigation;
            nav.mode = Navigation.Mode.None;
            button.navigation = nav;
            button.onClick.AddListener(() => { if (onClick != null) onClick(); });
            return button;
        }

        /// <summary>透明的点击区域（盖在一组元素上面）。</summary>
        public static Image HitArea(Transform parent, string name, float x, float y, float w, float h)
        {
            Image img = Img(parent, name, null, Clear, x, y, w, h);
            img.raycastTarget = true;
            return img;
        }

        /// <summary>绘本封面：皮面 + 缝线 + 纸页（铺满 parent，parent 应铺满屏幕）。返回纸页节点。</summary>
        public static RectTransform Book(Transform parent)
        {
            Image leather = FillImg(parent, "封面皮", null, Leather, Image.Type.Simple);
            leather.raycastTarget = true; // 挡住后面的点击
            FillImg(parent, "封面缝线", UI("Prims/stitch"), Kraft, Image.Type.Tiled, 14f, 14f, 14f, 14f).fillCenter = false;
            FillImg(parent, "纸页投影", UI("Prims/page_fill"), new Color(0.18f, 0.12f, 0.08f, 0.45f), Image.Type.Sliced, 68f, 72f, 62f, 56f);
            RectTransform page = Node("纸页", parent);
            Fill(page, 60f, 62f, 70f, 66f);
            FillImg(page, "纸面", UI("Prims/page_fill"), Paper, Image.Type.Sliced);
            FillImg(page, "纸面笔触", UI("Prims/paper_strokes"), Alpha(Color.white, 0.4f), Image.Type.Simple, 20f, 20f, 20f, 20f);
            FillImg(page, "描边", UI("Prims/page_line"), Ink, Image.Type.Sliced);
            return page;
        }

        /// <summary>横向虚线（平铺）。</summary>
        public static Image DashLine(Transform parent, string name, Color color, float x, float y, float w)
        {
            return Img(parent, name, UI("Prims/dash_h"), color, x, y - 3f, w, 6f, Image.Type.Tiled);
        }

        public static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                GameObject child = t.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }
    }
}
