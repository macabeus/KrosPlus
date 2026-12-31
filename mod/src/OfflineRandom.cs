#nullable disable
// How the RANDOM opponent looks on the page of OfflineMenu.cs. All of it is made of pictures that the
// game has loaded or can load: a purple hexagon with a question mark among the gods, and in the place
// of the chosen god one that stays in the dark, another every few seconds.

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Assets.Code.Game.Datas.Customisation;
using Assets.Code.Game.Main;
using UnityEngine;
using UnityEngine.UI;
using com.ankama.omg.bundle;
using com.ankama.omg.data;

namespace KrosPlus
{
    static class RandomCell
    {
        // The inside of a god's hexagon, in parts of its picture's width and height, from the top.
        static readonly Vector2[] inside = { new Vector2(.498f, .106f), new Vector2(.886f, .298f), new Vector2(.852f, .812f), new Vector2(.501f, .898f), new Vector2(.158f, .812f), new Vector2(.118f, .298f) };
        static Sprite dark;

        // picture: the free cell's; rim: a god's picture, whose rim is kept, in another colour.
        public static void Dress(Image picture, Sprite rim, Sprite glow, Text letters)
        {
            picture.sprite = rim;
            picture.material = null;                        // the game's reads the colour as a switch for grey
            picture.color = new Color(.62f, .75f, 1f);
            Layer(picture.transform, "KrosPlus inside", Inside(), Color.white, Vector2.zero, true);
            Layer(picture.transform, "KrosPlus glow", glow, new Color(1f, .7f, .25f, .45f), new Vector2(230f, 230f), false);

            var mark = Object.Instantiate(letters.gameObject, picture.transform, false);
            mark.name = "KrosPlus random";
            mark.SetActive(true);
            var text = mark.GetComponent<Text>();
            (text.text, text.fontSize, text.alignment, text.raycastTarget, text.color) = ("?", 160, TextAnchor.MiddleCenter, false, new Color(1f, .84f, .36f));
            (text.horizontalOverflow, text.verticalOverflow) = (HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow);
            Fill((RectTransform)mark.transform);
        }

        static void Fill(RectTransform rect)
        {
            (rect.anchorMin, rect.anchorMax, rect.pivot) = (Vector2.zero, Vector2.one, new Vector2(.5f, .5f));
            rect.sizeDelta = rect.anchoredPosition = Vector2.zero;
        }

        public static Image Layer(Transform parent, string name, Sprite sprite, Color color, Vector2 size, bool fill)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)) { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            (image.sprite, image.color, image.raycastTarget) = (sprite, color, false);
            if (sprite == null) image.enabled = false;      // it would be a white square
            if (fill) Fill(image.rectTransform); else image.rectTransform.sizeDelta = size;
            return image;
        }

        // Dark purple, lighter in the middle, with the shadow that the rim throws.
        static Sprite Inside()
        {
            if (dark != null) return dark;
            const int N = 256;
            var texture = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    var at = new Vector2((x + .5f) / N, 1f - (y + .5f) / N);
                    float deep = float.MaxValue;            // how far inside the nearest side
                    for (int i = 0; i < inside.Length; i++)
                    {
                        Vector2 a = inside[i], side = inside[(i + 1) % inside.Length] - a;
                        deep = Mathf.Min(deep, (side.x * (at.y - a.y) - side.y * (at.x - a.x)) / side.magnitude);
                    }
                    var c = Color.Lerp(new Color(.52f, .27f, .84f), new Color(.13f, .055f, .31f), Vector2.Distance(at, new Vector2(.5f, .47f)) / .42f)
                            * Mathf.Lerp(.45f, 1f, deep / .07f);
                    c.a = Mathf.Clamp01((deep + .004f) / .008f);
                    pixels[y * N + x] = c;
                }
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            dark = Sprite.Create(texture, new Rect(0, 0, N, N), new Vector2(.5f, .5f));
            dark.hideFlags = HideFlags.HideAndDontSave;
            return dark;
        }
    }

    // The right side of the page: a dark god on a pedestal, its portrait behind it under a violet sky, and what will be played.
    class RandomStage : MonoBehaviour
    {
        const float Each = 2.2f, Fade = .35f;               // seconds
        const int Around = 8;

        readonly Dictionary<God, Sprite> statues = new Dictionary<God, Sprite>();
        List<God> gods = new List<God>();
        UISpriteRenderer pedestal;
        readonly List<UISpriteRenderer> figures = new List<UISpriteRenderer>();     // the light around the god, then the god
        CanvasGroup figure;
        static Material light;
        int next;

        // What GodPreview shows behind a chosen god, in violet.
        static readonly Color Violet = new Color(.6f, .25f, 1f), Ghost = new Color(.75f, .5f, 1f);
        const float GhostAlpha = .95f, SkyFade = .5f;
        readonly Dictionary<God, GameObject> portraits = new Dictionary<God, GameObject>();
        Transform behind;                                   // where the game puts a god's portrait
        SpriteRenderer portrait, sky;
        Color skyBefore;
        float skyTint;

        public static RandomStage Make(MatchmakingUI ui, GodPreview preview, Sprite glow, Text letters, IEnumerable<God> gods)
        {
            var go = new GameObject("KrosPlus random stage", typeof(RectTransform)) { layer = ui.gameObject.layer };
            go.SetActive(false);
            go.transform.SetParent(ui.DeckSelectionUI.transform.parent, false);
            go.transform.SetSiblingIndex(ui.DeckSelectionUI.transform.GetSiblingIndex());
            var stage = go.AddComponent<RandomStage>();
            var dice = new System.Random();
            stage.gods = gods.OrderBy(_ => dice.Next()).ToList();
            stage.BuildBehind(preview);
            stage.Build(ui, glow, letters);
            return stage;
        }

        void BuildBehind(GodPreview preview)
        {
            const BindingFlags field = BindingFlags.Instance | BindingFlags.NonPublic;
            sky = typeof(GodPreview).GetField("m_backgroundSprite", field).GetValue(preview) as SpriteRenderer;
            var place = (Transform)typeof(GodPreview).GetField("m_alliedDummy", field).GetValue(preview);
            // Beside the game's, which is off while RANDOM is chosen.
            behind = new GameObject("KrosPlus portrait") { layer = place.gameObject.layer }.transform;
            behind.SetParent(preview.transform, false);
            behind.localPosition = place.localPosition;
            behind.localRotation = place.localRotation;
            behind.localScale = place.localScale;
            behind.SetParent(preview.transform.parent, true);
            behind.gameObject.SetActive(false);
        }

        void Build(MatchmakingUI ui, Sprite glow, Text letters)
        {
            RandomCell.Layer(transform, "Glow", glow, new Color(.55f, .25f, 1f, .5f), new Vector2(1090f, 1095f), false).rectTransform.anchoredPosition = new Vector2(505f, 317f);

            // The game's own statue, without what moves it.
            var copy = ReplayUI.Copy(ui.GodCustoPreview.gameObject, transform);
            foreach (var a in copy.GetComponentsInChildren<Animator>(true)) DestroyImmediate(a);
            foreach (var g in copy.GetComponentsInChildren<CanvasGroup>(true)) g.alpha = 1f;
            copy.name = "Statue";
            copy.SetActive(true);
            copy.transform.localScale = Vector3.one * .75f;
            ((RectTransform)copy.transform).anchoredPosition = new Vector2(505f, 147f);
            var parts = copy.GetComponentsInChildren<UISpriteRenderer>(true);
            foreach (var p in parts)
            {
                // The game may be fading them in, or have them grey.
                (p.material, p.color, p.raycastTarget) = (null, Color.white, false);
                p.transform.localScale = Vector3.one;
                p.rectTransform.anchoredPosition = Vector2.zero;
                p.gameObject.SetActive(p.name == "Pedestal");
            }
            pedestal = parts.First(p => p.name == "Pedestal");
            var god = parts.First(p => p.name == "GodImage");

            var holder = new GameObject("God", typeof(RectTransform), typeof(CanvasGroup)) { layer = gameObject.layer };
            holder.transform.SetParent(copy.transform, false);
            figure = holder.GetComponent<CanvasGroup>();
            (figure.alpha, figure.blocksRaycasts, figure.interactable) = (0f, false, false);
            // This shader takes only the shape from the picture. Without it there is no light around the god.
            var shape = Shader.Find("GUI/Text Shader");
            if (light == null && shape != null) light = new Material(shape) { hideFlags = HideFlags.HideAndDontSave };
            for (int i = light != null ? 0 : Around; i <= Around; i++)
            {
                var f = Instantiate(god.gameObject, holder.transform, false).GetComponent<UISpriteRenderer>();
                bool dark = i == Around;
                f.name = dark ? "Dark" : "Light";
                f.gameObject.SetActive(true);
                if (dark) f.color = new Color(.05f, .02f, .11f);
                else
                {
                    f.material = light;
                    f.color = new Color(.72f, .42f, 1f, .38f);
                    float turn = i * 2f * Mathf.PI / Around;
                    f.rectTransform.anchoredPosition = 6f * new Vector2(Mathf.Cos(turn), Mathf.Sin(turn));
                }
                figures.Add(f);
            }

            Line(letters, "RANDOM OPPONENT", 60, -150f, Color.white);
            Line(letters, "Any god, any built-in deck", 36, -214f, new Color(.78f, .77f, .92f));
        }

        void Line(Text letters, string words, int size, float y, Color color)
        {
            var line = Instantiate(letters.gameObject, transform, false);
            line.name = words;
            line.SetActive(true);
            var text = line.GetComponent<Text>();
            (text.text, text.fontSize, text.alignment, text.color, text.raycastTarget) = (words, size, TextAnchor.MiddleCenter, color, false);
            (text.horizontalOverflow, text.verticalOverflow) = (HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow);
            var rect = (RectTransform)line.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2(516f, y);
        }

        // Unity stops these with the page, or when a god is chosen.
        void OnEnable()
        {
            Show(0f);
            behind.gameObject.SetActive(true);
            skyTint = 0f;
            if (sky != null) skyBefore = sky.material.GetColor("_GodColor");
            StartCoroutine(LoadPedestal());
            StartCoroutine(Parade());
        }

        void OnDisable()
        {
            if (behind != null) behind.gameObject.SetActive(false);
            if (sky == null) return;
            // The game does not set it again for the god that was chosen before RANDOM.
            sky.material.SetColor("_GodColor", skyBefore);
            sky.material.SetFloat("_TintFactor", 0f);
        }

        void LateUpdate()
        {
            if (sky == null) return;
            skyTint = Mathf.Min(1f, skyTint + Time.unscaledDeltaTime / SkyFade);
            // A god that was still loading sets its own colour when it is ready.
            var now = sky.material.GetColor("_GodColor");
            if (now != Violet) { skyBefore = now; sky.material.SetColor("_GodColor", Violet); }
            sky.material.SetFloat("_TintFactor", skyTint);
        }

        void Show(float part)
        {
            figure.alpha = part;
            if (portrait != null) portrait.color = new Color(Ghost.r, Ghost.g, Ghost.b, GhostAlpha * part);
        }

        void SetPortrait(GameObject prefab)
        {
            foreach (Transform old in behind) Destroy(old.gameObject);
            portrait = prefab != null ? Instantiate(prefab, behind, false).GetComponentInChildren<SpriteRenderer>() : null;
            Show(0f);
        }

        IEnumerator Parade()
        {
            while (gods.Count > 0)
            {
                var god = gods[next++ % gods.Count];
                if (!statues.TryGetValue(god, out var statue))
                {
                    yield return GameSingleton.Instance.GodUIAssetDictionnary[god].LoadGodPreview(s => statue = s);
                    statues[god] = statue;
                }
                if (statue == null) { yield return null; continue; }
                if (!portraits.TryGetValue(god, out var prefab))
                {
                    yield return GameSingleton.Instance.GodUIAssetDictionnary[god].LoadDeckSelectionPreviewGod(p => prefab = p);
                    portraits[god] = prefab;
                }
                SetPortrait(prefab);
                foreach (var f in figures) { f.sprite = statue; f.SetNativeSize(); }
                for (float t = 0f; t < Fade; t += Time.unscaledDeltaTime) { Show(t / Fade); yield return null; }
                Show(1f);
                yield return new WaitForSecondsRealtime(Each);
                for (float t = 0f; t < Fade; t += Time.unscaledDeltaTime) { Show(1f - t / Fade); yield return null; }
                Show(0f);
            }
        }

        // Sram's plain pedestal is the purple one. Until it is there the last god's stays.
        IEnumerator LoadPedestal()
        {
            var all = OmgMain.CustomisationDictionary;
            if (!all.DefaultCustomisations.GetCustos(God.Sram).TryGetValue(CustomisationSlotType.Pedestal, out uint id)) yield break;
            var path = all.GetPedestal(id)?.previewSpritePath;
            if (path == null) yield break;
            var bundle = AssetBundleManager.LoadAssetBundle("customisations");
            while (!bundle.isDone) yield return null;
            var sprite = path.LoadImmediate("customisations");
            AssetBundleManager.UnloadAssetBundle("customisations");
            if (sprite == null) yield break;
            pedestal.sprite = sprite;
            pedestal.SetNativeSize();
        }
    }
}
