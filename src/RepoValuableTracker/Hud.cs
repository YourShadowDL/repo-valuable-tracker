using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RepoValuableTracker
{
    /// <summary>HUD на IMGUI: панель со счётчиком ценностей уровня.</summary>
    public partial class TrackerBehaviour
    {
        private struct HudRow
        {
            public string Left;
            public string Right;
            public Color LeftColor;
            public Color RightColor;
            public bool Bold;
            public bool Separator;
        }

        private Font _hudFont;
        private GUIStyle _hudStyle;
        private bool _guiErrorLogged;
        private readonly List<HudRow> _hudRows = new List<HudRow>();

        private static readonly Color ColBg = new Color(0.045f, 0.052f, 0.07f, 0.84f);
        private static readonly Color ColAccent = new Color(1f, 0.69f, 0.23f, 0.95f);
        private static readonly Color ColLabel = new Color(0.88f, 0.91f, 0.96f, 1f);
        private static readonly Color ColGold = new Color(1f, 0.85f, 0.35f, 1f);
        private static readonly Color ColGreen = new Color(0.50f, 0.92f, 0.62f, 1f);
        private static readonly Color ColRed = new Color(1f, 0.42f, 0.42f, 1f);
        private static readonly Color ColOrange = new Color(1f, 0.64f, 0.28f, 1f);
        private static readonly Color ColDim = new Color(1f, 1f, 1f, 0.38f);
        private static readonly Color ColSep = new Color(1f, 1f, 1f, 0.16f);

        private static bool LangRu
        {
            get { return !string.Equals(Plugin.CfgLanguage.Value, "en", StringComparison.OrdinalIgnoreCase); }
        }

        private static string Money(float v)
        {
            long n = (long)Math.Round(v);
            return "$" + n.ToString("N0", CultureInfo.InvariantCulture);
        }

        private static string MoneyLuck(float v)
        {
            long n = (long)Math.Round(v);
            return "-$" + n.ToString("N0", CultureInfo.InvariantCulture);
        }

        private static string Pcs(int n, bool ru)
        {
            return n.ToString(CultureInfo.InvariantCulture) + (ru ? " шт." : " pcs");
        }

        private void EnsureHud()
        {
            if (_hudStyle != null) return;
            try
            {
                _hudFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Tahoma", "Arial", "Verdana" }, 16);
            }
            catch
            {
                _hudFont = null;
            }
            _hudStyle = new GUIStyle
            {
                wordWrap = false,
                richText = false,
                clipping = TextClipping.Overflow,
                alignment = TextAnchor.MiddleLeft
            };
            if (_hudFont != null) _hudStyle.font = _hudFont;
            _hudStyle.normal.textColor = Color.white;
        }

        private void OnGUI()
        {
            if (!_showHud || !Plugin.CfgEnabled.Value) return;
            var ev = Event.current;
            if (ev == null || ev.type != EventType.Repaint) return;

            EnsureHud();
            if (_hudStyle == null) return;

            try
            {
                DrawHud();
            }
            catch (Exception ex)
            {
                if (!_guiErrorLogged)
                {
                    _guiErrorLogged = true;
                    Plugin.Log.LogError("[RVT] Ошибка отрисовки HUD: " + ex);
                }
            }
        }

        private void BuildHudRows()
        {
            _hudRows.Clear();
            bool ru = LangRu;
            int totalCount = _levelCount + _zoneCount;
            float totalValue = _levelValue + _zoneValue;

            if (Plugin.CfgShowHeader.Value)
            {
                _hudRows.Add(new HudRow
                {
                    Left = ru ? "ЦЕННОСТИ УРОВНЯ" : "LEVEL VALUABLES",
                    LeftColor = ColAccent,
                    Right = (Plugin.CfgToggleKey.Value ?? "F8") + (ru ? " — скрыть" : " — hide"),
                    RightColor = ColDim,
                    Bold = true
                });
                _hudRows.Add(new HudRow { Separator = true });
            }

            _hudRows.Add(new HudRow
            {
                Left = ru ? "В локации" : "In location",
                LeftColor = ColLabel,
                Right = Pcs(_levelCount, ru) + "  ·  " + Money(_levelValue),
                RightColor = ColGold
            });

            if (Plugin.CfgShowZone.Value)
            {
                _hudRows.Add(new HudRow
                {
                    Left = ru ? "У квоты" : "At the quota",
                    LeftColor = ColLabel,
                    Right = Pcs(_zoneCount, ru) + "  ·  " + Money(_zoneValue),
                    RightColor = ColGold
                });
            }

            _hudRows.Add(new HudRow { Separator = true });

            _hudRows.Add(new HudRow
            {
                Left = ru ? "Сейчас на уровне" : "On level now",
                LeftColor = Color.white,
                Right = Pcs(totalCount, ru) + "  ·  " + Money(totalValue),
                RightColor = ColGold,
                Bold = true
            });

            if (Plugin.CfgShowSold.Value)
            {
                _hudRows.Add(new HudRow
                {
                    Left = ru ? "Сдано" : "Extracted",
                    LeftColor = ColLabel,
                    Right = Pcs(_soldCount, ru) + "  ·  +" + Money(_soldValue),
                    RightColor = ColGreen
                });
            }

            if (Plugin.CfgShowBroken.Value && _brokenCount > 0)
            {
                _hudRows.Add(new HudRow
                {
                    Left = ru ? "Сломано" : "Broken",
                    LeftColor = ColLabel,
                    Right = Pcs(_brokenCount, ru) + "  ·  " + MoneyLuck(_brokenValue),
                    RightColor = ColRed
                });
            }

            if (Plugin.CfgShowWear.Value && _wearLoss > 0.5f)
            {
                _hudRows.Add(new HudRow
                {
                    Left = ru ? "Просела цена" : "Value lost",
                    LeftColor = ColLabel,
                    Right = MoneyLuck(_wearLoss),
                    RightColor = ColOrange
                });
            }
        }

        private void DrawHud()
        {
            BuildHudRows();
            if (_hudRows.Count == 0) return;

            float res = Screen.height > 0 ? Screen.height / 1080f : 1f;
            float cfgScale = Mathf.Clamp(Plugin.CfgScale.Value, 0.5f, 3f);
            float scale = Mathf.Clamp(res * cfgScale, 0.4f, 6f);

            int fontSize = Mathf.Max(9, Mathf.RoundToInt(17f * scale));
            int titleSize = Mathf.Max(10, Mathf.RoundToInt(18f * scale));
            int pad = Mathf.RoundToInt(14f * scale);
            int colGap = Mathf.RoundToInt(16f * scale);
            int accentW = Mathf.Max(2, Mathf.RoundToInt(4f * scale));
            int sepH = Mathf.Max(4, Mathf.RoundToInt(10f * scale));

            // Измеряем строки, чтобы панель сама подстроилась под язык/значения.
            int maxL = 0, maxR = 0, contentH = 0;
            for (int i = 0; i < _hudRows.Count; i++)
            {
                var r = _hudRows[i];
                if (r.Separator)
                {
                    contentH += sepH;
                    continue;
                }
                int fs = r.Bold ? titleSize : fontSize;
                _hudStyle.fontSize = fs;
                _hudStyle.fontStyle = r.Bold ? FontStyle.Bold : FontStyle.Normal;
                int lw = Mathf.CeilToInt(_hudStyle.CalcSize(new GUIContent(r.Left)).x);
                int rw = string.IsNullOrEmpty(r.Right) ? 0 : Mathf.CeilToInt(_hudStyle.CalcSize(new GUIContent(r.Right)).x);
                if (lw > maxL) maxL = lw;
                if (rw > maxR) maxR = rw;
                contentH += Mathf.RoundToInt(fs * 1.5f);
            }

            int contentW = maxL + (maxR > 0 ? colGap + maxR : 0);
            int panelW = contentW + pad * 2 + accentW;
            int panelH = contentH + pad * 2;

            float offX = Plugin.CfgOffsetX.Value * res;
            float offY = Plugin.CfgOffsetY.Value * res;
            string pos = Plugin.CfgPosition.Value ?? "TopRight";
            bool rightSide = pos.IndexOf("Right", StringComparison.OrdinalIgnoreCase) >= 0;
            bool bottomSide = pos.IndexOf("Bottom", StringComparison.OrdinalIgnoreCase) >= 0;

            float px = rightSide ? Screen.width - panelW - offX : offX;
            float py = bottomSide ? Screen.height - panelH - offY : offY;
            px = Mathf.Clamp(px, 0f, Mathf.Max(0f, Screen.width - panelW));
            py = Mathf.Clamp(py, 0f, Mathf.Max(0f, Screen.height - panelH));

            int x = Mathf.RoundToInt(px);
            int y = Mathf.RoundToInt(py);

            var prevColor = GUI.color;
            GUI.color = ColBg;
            GUI.DrawTexture(new Rect(x, y, panelW, panelH), Texture2D.whiteTexture);
            GUI.color = ColAccent;
            GUI.DrawTexture(new Rect(x, y, accentW, panelH), Texture2D.whiteTexture);
            GUI.color = prevColor;

            int blockX = x + accentW + pad;
            int cy = y + pad;

            for (int i = 0; i < _hudRows.Count; i++)
            {
                var r = _hudRows[i];
                if (r.Separator)
                {
                    GUI.color = ColSep;
                    GUI.DrawTexture(new Rect(blockX, cy + sepH / 2, contentW, Mathf.Max(1f, Mathf.Round(scale * res * 0.7f))), Texture2D.whiteTexture);
                    GUI.color = prevColor;
                    cy += sepH;
                    continue;
                }

                int fs = r.Bold ? titleSize : fontSize;
                int rowH = Mathf.RoundToInt(fs * 1.5f);
                _hudStyle.fontSize = fs;
                _hudStyle.fontStyle = r.Bold ? FontStyle.Bold : FontStyle.Normal;

                _hudStyle.alignment = TextAnchor.MiddleLeft;
                _hudStyle.normal.textColor = r.LeftColor;
                GUI.Label(new Rect(blockX, cy, maxL + 2, rowH), r.Left);

                if (maxR > 0 && !string.IsNullOrEmpty(r.Right))
                {
                    _hudStyle.alignment = TextAnchor.MiddleRight;
                    _hudStyle.normal.textColor = r.RightColor;
                    GUI.Label(new Rect(blockX + maxL + colGap, cy, maxR + 2, rowH), r.Right);
                }
                cy += rowH;
            }
        }
    }
}
