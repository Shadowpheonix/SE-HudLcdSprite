using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.World;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using VRage.Game.Definitions;
using VRage.Game.GUI.TextPanel;
using VRage.Render11.Common;
using VRage.Render11.Resources;
using VRage.Utils;
using VRageMath;
using VRageRender;
using VRageRender.Messages;
using Sandbox.ModAPI.Ingame;

namespace HudSprite;

public partial class Plugin
{
    static readonly Dictionary<string, Color> _colorByName =
        typeof(Color).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.CanRead && p.PropertyType == typeof(Color))
            .ToDictionary(p => p.Name.ToLower(), p => (Color)p.GetValue(null));

    public class HudSpriteSurface : IDisposable
    {
        [Flags]
        public enum RestrictionEnum
        {
            None = 0,
            Camera = 1,
            First = 2,
            Third = 4,
            Any = 7,
        }

        public MyTextPanelComponent Comp { get; private set; }
        public int SurfaceIndex { get; }
        public Vector2 TopLeft => _topLeft;
        public float Scale => _scale;
        public Color TextColor => _textColor;
        public bool HasBackground => _hasBackground;
        public Color BackgroundColor => _backgroundColor;
        public float Opacity => _opacity;
        public bool HasRange => _hasRange;
        public bool NoHideHud => _noHideHud;

        private Vector2 _topLeft;
        private float _scale;
        private Color _textColor;
        private bool _hasBackground;
        private Color _backgroundColor = new Color(0f, 0f, 0f, 0.5f);
        private float _opacity = 1f;
        private bool _noHideHud;
        private bool _hasRange;
        private int _range = 100;
        private RestrictionEnum _restrictions = RestrictionEnum.Any;
        private string _fontOverride = "";

        public string? OffscreenTextureName { get; private set; }
        public bool ShouldDraw { get; private set; } = true;

        private readonly Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider _surfaceProvider;
        private bool _textureCreated = false;
        private readonly StringBuilder? _publicTitle;
        private bool? _configFromTitle = null;
        private string? _prevPublicTitle = null;
        private string? _prevCustomName = null;
        private string? _prevCustomDataText = null;
        private float _prevCompScale;
        private Color _prevCompColor;

        public HudSpriteSurface(Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider block, MyTextPanelComponent comp, int surfaceIndex)
        {
            _surfaceProvider = block;
            Comp = comp;
            SurfaceIndex = surfaceIndex;
            _publicTitle = (surfaceIndex == 0 && comp.m_block is MyTextPanel panel) ? panel.PublicTitle : null;
        }

        static readonly char[] _configSeparator = [':'];
        static readonly Vector2D _defaultPos = new Vector2D(-0.98, -0.2);

        /// <summary>
        /// 
        /// </summary>
        /// <returns>False if hudlcd config is not found.</returns>
        public bool UpdateSettings(bool forced = false)
        {
            if (!forced)
            {
                bool configChanged = false;
                if (_configFromTitle == true)
                {
                    configChanged = _prevPublicTitle != _publicTitle?.ToString() ||
                                    _prevCustomName != Comp.m_block.CustomName.ToString();
                }
                else if (_configFromTitle == false)
                {
                    configChanged = _prevCustomDataText != Comp.m_block.CustomData ||
                                    _prevCustomName != Comp.m_block.CustomName.ToString();
                }
                else
                {
                    configChanged = true;
                }
                configChanged |= _prevCompScale != Comp.FontSize || _prevCompColor != Comp.FontColor;

                if (!configChanged)
                {
                    return true;
                }
            }

            _prevCustomDataText = Comp.m_block.CustomData;
            _prevCustomName = Comp.m_block.CustomName.ToString();
            _prevCompScale = Comp.FontSize;
            _prevCompColor = Comp.FontColor;

            if (!string.IsNullOrWhiteSpace(_prevCustomName))
            {
                string[] nameLines = _prevCustomName.ToLower().Split(_newline, StringSplitOptions.RemoveEmptyEntries);
                foreach (string line in nameLines)
                {
                    if (TryGetTagSurfaceIndex(line, Settings.ScanAllText, out int lineSurfaceIndex) &&
                        lineSurfaceIndex == SurfaceIndex)
                    {
                        ParseConfig(Comp, line, out _topLeft, out _scale, out _textColor);
                        _configFromTitle = false;
                        return true;
                    }
                }
            }

            if (SurfaceIndex == 0 && _publicTitle != null)
            {
                string publicTitle = _publicTitle.ToString();
                _prevPublicTitle = publicTitle;
                if (TryGetTagSurfaceIndex(publicTitle, false, out int titleSurfaceIndex) && titleSurfaceIndex == 0)
                {
                    ParseConfig(Comp, publicTitle, out _topLeft, out _scale, out _textColor);
                    _configFromTitle = true;
                    return true;
                }
            }
            else
            {
                _prevPublicTitle = null;
            }

            if (!string.IsNullOrWhiteSpace(Comp.m_block.CustomData))
            {
                string[] lines = Comp.m_block.CustomData.ToLower().Split(_newline, StringSplitOptions.RemoveEmptyEntries);
                for (int l = 0; l < lines.Length; l++)
                {
                    string line = lines[l];
                    if (string.IsNullOrWhiteSpace(line) ||
                        !TryGetTagSurfaceIndex(line, Settings.ScanAllText, out int lineSurfaceIndex) ||
                        lineSurfaceIndex != SurfaceIndex)
                        continue;

                    ParseConfig(Comp, line, out _topLeft, out _scale, out _textColor);
                    _configFromTitle = false;
                    return true;
                }
            }
            _configFromTitle = null;
            return false;
        }

        private void ParseConfig(MyTextPanelComponent comp, string text, out Vector2 topLeft, out float scale, out Color textColor)
        {
            Vector2D posD = _defaultPos;
            double scaleD = comp.FontSize;
            textColor = comp.FontColor;
            _hasBackground = false;
            _backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            _opacity = 1f;
            _noHideHud = false;
            _hasRange = false;
            _range = 100;
            _restrictions = RestrictionEnum.Any;
            _fontOverride = "";

            int tagIndex = text.IndexOf(HUDLCD_TAG);
            string[] args = text.Substring(tagIndex).Trim().Split(_configSeparator, 6);
            for (int i = 1; i < Math.Min(6, args.Length); i++)
            {
                if (string.IsNullOrWhiteSpace(args[i]))
                    continue;

                switch (i)
                {
                    case 1: // x position
                        posD.X = TryParseOrDefault(args[i], posD.X);
                        break;
                    case 2: // y position
                        posD.Y = TryParseOrDefault(args[i], posD.Y);
                        break;
                    case 3:
                        scaleD = (float)TryParseOrDefault(args[i], scaleD);
                        break;
                    case 4:
                        if (TryParseConfigColor(args[i], out Color colonTextColor))
                        {
                            textColor = colonTextColor;
                        }
                        break;
                    case 5:
                        // text shadow; not used
                        break;
                }
            }

            Match match = Regex.Match(text, @"(?ix)\b([\d.+-]+)\s*[x*]\s*([\d.+-]+)\b");
            if (match.Success)
            {
                posD.X = TryParseOrDefault(match.Groups[1].Value, posD.X);
                posD.Y = TryParseOrDefault(match.Groups[2].Value, posD.Y);
            }

            match = Regex.Match(text, @"(?ix)@\s*([\d.+-]+)");
            if (match.Success)
            {
                scaleD = TryParseOrDefault(match.Groups[1].Value, scaleD);
            }

            match = Regex.Match(text, @"(?ix)#\s*([a-z]+|[0-9a-f]{6}|[0-9a-f]{2},[0-9a-f]{2},[0-9a-f]{2})");
            if (match.Success)
            {
                if (TryParseConfigColor(match.Groups[1].Value, out Color configTextColor))
                {
                    textColor = configTextColor;
                }
            }

            if (text.IndexOf("monospace", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _fontOverride = "Monospace";
            }

            _noHideHud = text.IndexOf("nohide", StringComparison.OrdinalIgnoreCase) >= 0;

            match = Regex.Match(text, @"(?ix)\bopacity\b\s*=\s*(?<opacity>(?:\d+(?:\.\d*)?|\.\d+))(?=$|\s)");
            if (match.Success && float.TryParse(match.Groups["opacity"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float opacity))
            {
                _opacity = MathHelper.Clamp(opacity, 0f, 1f);
            }

            match = Regex.Match(text, @"(?ix)\b(?:background|bg)\b(?:\s*=\s*(?<color>[a-z]+|[0-9a-f]{6}|[0-9a-f]{2},[0-9a-f]{2},[0-9a-f]{2})(?:\s*,\s*(?<opacity>\d+))?)?");
            if (match.Success)
            {
                _hasBackground = true;
                string colorText = match.Groups["color"].Value;
                int backgroundOpacity = 50;
                if (!string.IsNullOrEmpty(match.Groups["opacity"].Value))
                {
                    int.TryParse(match.Groups["opacity"].Value, out backgroundOpacity);
                }

                if (string.IsNullOrEmpty(colorText))
                {
                    _backgroundColor = Color.Black;
                }
                else if (TryParseConfigColor(colorText, out Color backgroundColor))
                {
                    _backgroundColor = backgroundColor;
                }
                _backgroundColor.A = (byte)(MathHelper.Clamp(backgroundOpacity, 0, 100) * byte.MaxValue / 100);
            }
            _backgroundColor.A = (byte)(_backgroundColor.A * _opacity);

            match = Regex.Match(text, @"(?ix)\brange\b(?:\s*=\s*(?<range>\d+))?");
            if (match.Success)
            {
                _hasRange = true;
                if (!string.IsNullOrEmpty(match.Groups["range"].Value))
                {
                    int.TryParse(match.Groups["range"].Value, out _range);
                }
                else
                {
                    _range = 100;
                }
            }

            MatchCollection restrictionMatches = Regex.Matches(text, @"(?ix)\b(first|third|camera)\b");
            if (restrictionMatches.Count > 0)
            {
                _restrictions = RestrictionEnum.None;
                foreach (Match restriction in restrictionMatches)
                {
                    switch (restriction.Groups[1].Value.ToLower())
                    {
                        case "first":
                            _restrictions |= RestrictionEnum.First;
                            break;
                        case "third":
                            _restrictions |= RestrictionEnum.Third;
                            break;
                        case "camera":
                            _restrictions |= RestrictionEnum.Camera;
                            break;
                    }
                }
            }

            // change [-1,1] top left, [1,-1] bottom right used by hudlcd to [0,0], [1,1] used by rendering
            posD.X = (posD.X + 1) * 0.5;
            posD.Y = (-posD.Y + 1) * 0.5;
            scaleD *= 0.682; // match with original hudlcd

            topLeft = (Vector2)posD;
            scale = (float)scaleD;
        }

        private bool TryParseConfigColor(string text, out Color color)
        {
            text = text.Trim().ToLower();
            if (_colorByName.TryGetValue(text, out color))
            {
                return true;
            }

            string[] parts = text.Split(',');
            if (parts.Length == 3 &&
                byte.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
                byte.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
                byte.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber, null, out byte b))
            {
                color = new Color(r, g, b);
                return true;
            }

            if (text.Length == 6 &&
                byte.TryParse(text.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out r) &&
                byte.TryParse(text.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out g) &&
                byte.TryParse(text.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out b))
            {
                color = new Color(r, g, b);
                return true;
            }

            color = TextColor;
            return false;
        }

        private static double TryParseOrDefault(string str, double defaultValue)
        {
            return double.TryParse(str, out var val) ? val : defaultValue;
        }

        private bool UpdateVisibility()
        {
            if (MySession.Static is null)
            {
                return false;
            }

            if (_hasRange)
            {
                var player = MySession.Static.LocalHumanPlayer;
                if (player is null)
                {
                    return false;
                }

                if (player.Controller.ControlledEntity is not IMyTerminalBlock)
                {
                    if (Comp.m_block.OwnerId == 0L ||
                        Comp.m_block.OwnerId != player.Identity.IdentityId)
                    {
                        return false;
                    }

                    Vector3D blockPosition = Comp.m_block.PositionComp.GetPosition();
                    Vector3D playerPosition = player.GetPosition();
                    return Vector3D.Distance(blockPosition, playerPosition) <= _range;
                }

                if (MySession.Static.ControlledEntity is not MyCockpit cockpit ||
                    Comp.m_block.CubeGrid != cockpit.CubeGrid)
                {
                    return false;
                }
            }

            if (MySession.Static.ControlledEntity is not MyCockpit)
            {
                return false;
            }

            if (_restrictions == RestrictionEnum.Any)
            {
                return true;
            }

            bool firstPerson = MySession.Static.CameraController.IsInFirstPersonView;
            bool camera = MySession.Static.CameraController.Entity is IMyCameraBlock ||
                          MySession.Static.CameraController.Entity is IMyUserControllableGun;

            return (_restrictions & (firstPerson ? RestrictionEnum.First : RestrictionEnum.Third)) != 0 ||
                   (_restrictions & RestrictionEnum.Camera) != 0 && camera;
        }

        private enum TagType
        {
            LineStart = 0,
            ColorStart = 1,
            ColorEnd = 2,
            Reset = 3,
        }

        static readonly MyStringHash _fontMonospace = MyStringHash.GetOrCompute("Monospace");
        const string COLOR_TAG_START = "<color=";
        const char COLOR_TAG_END = '>';
        const string RESET_TAG = "<reset>";

        private struct TagToken(TagType type, int startIndex)
        {
            public TagType Type = type;
            public int StartIndex = startIndex;
            public readonly int EndIndex => StartIndex + Type switch
            {
                TagType.ColorStart => COLOR_TAG_START.Length,
                TagType.ColorEnd => 1,
                TagType.Reset => RESET_TAG.Length,
                _ => throw new Exception(),
            };
        }

        // reused globally to reduce allocations
        private static readonly List<TagToken> _tempTokens = [];

        /// <summary>
        /// 
        /// </summary>
        /// <param name="update10"></param>
        /// <returns>False if this instance is invalid and should be disposed.</returns>
        public bool Update(bool update10)
        {
            if (update10)
            {
                if (_surfaceProvider.GetSurface(SurfaceIndex) is not MyTextPanelComponent newComp)
                {
                    // unsure if the surface is ever null or not MyTextPanelComponent
                    return false;
                }

                if (newComp != Comp)
                {
                    // surface comp changed, likely due to a surface rotation change
                    DestroyTexture();
                    Comp = newComp;
                }

                if (!UpdateSettings())
                {
                    return false;
                }

                ShouldDraw = !_blocksToNotDraw.Contains(Comp.m_block.EntityId) && UpdateVisibility();

                if (ShouldDraw && Comp.m_textureGenerated && Comp.ContentType is ContentType.SCRIPT && Comp.m_block.IsWorking)
                {
                    CreateTexture();
                }
                else
                {
                    DestroyTexture();
                }
            }

            if (ShouldDraw && Comp.ContentType is ContentType.TEXT_AND_IMAGE)
            {
                var screenWidth = MyGuiManager.GetFullscreenRectangle().Width;
                var font = MyFontDefinition.GetFont(Comp.Font.SubtypeId);
                Color color = TextColor;

                string[] lines = Comp.Text.Split('\n');
                for (int l = 0; l < lines.Length; l++)
                {
                    // match original hudlcd position/line spacing
                    Vector2 offset;
                    float scale = Scale;
                    bool useMonospace = Comp.Font.SubtypeId == _fontMonospace ||
                                        _fontOverride.Equals("Monospace", StringComparison.OrdinalIgnoreCase);
                    if (useMonospace)
                    {
                        offset = new Vector2(0, -0.0045f + (0.02825f * l)) * Scale;
                        scale *= 1.018f;
                    }
                    else
                    {
                        offset = new Vector2(0.0001f, -0.005f + (0.0229f * l)) * Scale;
                    }

                    if (TopLeft.X + offset.X >= 1 || TopLeft.Y + offset.Y >= 1)
                    {
                        break; // early out for nonvisible text
                    }

                    var line = lines[l];
                    if (_hasBackground)
                    {
                        float lineWidth = GetStringWidth(line, font, scale, screenWidth);
                        DrawBackground(TopLeft + offset, lineWidth, scale);
                    }

                    // identify tags
                    int i = 0;
                    _tempTokens.Clear();
                    List<TagToken> tokens = _tempTokens;
                    tokens.Add(new TagToken(TagType.LineStart, 0));
                    while (i < line.Length)
                    {
                        if (line[i] is '<')
                        {
                            if (line.Length >= i + COLOR_TAG_START.Length && line.IndexOf(COLOR_TAG_START, i, COLOR_TAG_START.Length) == i)
                            {
                                tokens.Add(new TagToken(TagType.ColorStart, i));
                                i += COLOR_TAG_START.Length;
                            }
                            else if (line.Length >= i + RESET_TAG.Length && line.IndexOf(RESET_TAG, i, RESET_TAG.Length) == i)
                            {
                                tokens.Add(new TagToken(TagType.Reset, i));
                                i += RESET_TAG.Length;
                            }
                            else
                            {
                                i++;
                            }
                        }
                        else if (line[i] is '>' && tokens.Count > 0 && tokens[tokens.Count - 1].Type is TagType.ColorStart)
                        {
                            tokens.Add(new TagToken(TagType.ColorEnd, i));
                            i++;
                        }
                        else
                        {
                            i++;
                        }
                    }

                    if (tokens.Count > 1) // always has at least 1 LineStart token
                    {
                        float xOffset = 0;

                        int prevSegmentEndIndex = 0;
                        for (int t = 0; t < tokens.Count; t++)
                        {
                            TagToken token = tokens[t];
                            int segmentStart = prevSegmentEndIndex;
                            int segmentEnd = (t + 1) < tokens.Count ? tokens[t + 1].StartIndex : line.Length;
                            if (token.Type is TagType.ColorStart && t + 1 < tokens.Count)
                            {
                                TagToken nextToken = tokens[t + 1];
                                if (nextToken.Type is TagType.ColorEnd)
                                {
                                    if (TryParseColor(line.Substring(token.EndIndex, nextToken.StartIndex - token.EndIndex), out Color newColor))
                                    {
                                        color = newColor;
                                        segmentStart = nextToken.EndIndex;
                                    }
                                    t++;
                                    segmentEnd = (t + 1) < tokens.Count ? tokens[t + 1].StartIndex : line.Length;
                                }
                            }
                            else if (token.Type is TagType.Reset)
                            {
                                color = TextColor;
                                segmentStart = token.EndIndex;
                            }

                            string text = line.Substring(segmentStart, segmentEnd - segmentStart);
                            if (text.Length > 0)
                            {
                                Vector2 pos = TopLeft + offset + new Vector2(xOffset, 0);
                                DrawString(text, pos, scale, color);
                                xOffset += GetStringWidth(text, font, scale, screenWidth);
                            }

                            prevSegmentEndIndex = segmentEnd;
                        }
                    }
                    else
                    {
                        DrawString(line, TopLeft + offset, scale, color);
                    }
                }
            }

            if (ShouldDraw && Comp.ContentType is ContentType.SCRIPT && _opacity < 1f)
            {
                DrawScriptSurface();
            }

            return true;
        }

        private static bool TryParseColor(string str, out Color color)
        {
            if (_colorByName.TryGetValue(str, out color))
            {
                return true;
            }
            else
            {
                if (str.Length == 6 &&
                    byte.TryParse(str.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte hexR) &&
                    byte.TryParse(str.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte hexG) &&
                    byte.TryParse(str.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte hexB))
                {
                    color = new Color(hexR, hexG, hexB);
                    return true;
                }

                string[] args = str.Split([','], 4);
                if (args.Length == 3)
                {
                    // only rgb
                    if (byte.TryParse(args[0], System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
                        byte.TryParse(args[1], System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
                        byte.TryParse(args[2], System.Globalization.NumberStyles.HexNumber, null, out byte b))
                    {
                        color = new Color(r, g, b);
                        return true;
                    }
                }
                else if (args.Length == 4)
                {
                    // rgba
                    if (byte.TryParse(args[0], System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
                        byte.TryParse(args[1], System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
                        byte.TryParse(args[2], System.Globalization.NumberStyles.HexNumber, null, out byte b) &&
                        byte.TryParse(args[3], System.Globalization.NumberStyles.HexNumber, null, out byte a))
                    {
                        color = new Color(r, g, b, a);
                        return true;
                    }
                }
            }
            return false;
        }

        // use this instead of MyGuiManager.DrawString() to avoid snapping positions to pixels
        private void DrawString(string text, Vector2 pos, float scale, Color color)
        {
            Vector2 normalizedPos = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(pos, true);
            color.A = (byte)(color.A * _opacity);
            int fontId = (int)Comp.Font.SubtypeId;
            if (_fontOverride.Equals("Monospace", StringComparison.OrdinalIgnoreCase))
            {
                fontId = (int)_fontMonospace;
            }
            MyRenderProxy.DrawString(fontId, normalizedPos, color, text, scale, float.PositiveInfinity, true);
        }

        private void DrawBackground(Vector2 topLeft, float normalizedWidth, float scale)
        {
            Vector2 pixelTopLeft = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(topLeft, true);
            float screenWidth = MyGuiManager.GetFullscreenRectangle().Width;
            float screenHeight = MyGuiManager.GetFullscreenRectangle().Height;
            float width = Math.Max(normalizedWidth * screenWidth, scale * 2f);
            float height = scale * 32f;
            Vector2 center = pixelTopLeft + new Vector2(width * 0.5f, height * 0.5f);
            Vector2 size = new Vector2(width, height);
            Vector2 right = Vector2.UnitX;

            MyRenderProxy.DrawSpriteAtlas(
                "SquareIgnoreDepth",
                center,
                Vector2.Zero,
                Vector2.One,
                right,
                Vector2.One,
                _backgroundColor,
                size * 0.5f,
                ignoreBounds: false,
                null);
        }

        public void DrawScriptSurface()
        {
            string? textureName = TryGetScriptTextureName();
            if (textureName is null ||
                !MyManagers.FileTextures.TryGetTexture(textureName, out IUserGeneratedTexture texture) ||
                !texture.IsLoaded)
            {
                return;
            }

            Vector2 pixelTopLeft = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(TopLeft, true);
            float width = Comp.SurfaceSize.X * Scale;
            float height = Comp.SurfaceSize.Y * Scale;
            Vector2 center = pixelTopLeft + new Vector2(width * 0.5f, height * 0.5f);

            MyRenderProxy.DrawSpriteAtlas(
                textureName,
                center,
                Vector2.Zero,
                Vector2.One,
                Vector2.UnitX,
                Vector2.One,
                new Color(byte.MaxValue, byte.MaxValue, byte.MaxValue, (byte)(_opacity * byte.MaxValue)),
                new Vector2(width, height) * 0.5f,
                ignoreBounds: false,
                null);
        }

        private string? TryGetScriptTextureName()
        {
            if (Comp.Script == "TSS_CameraDisplay_2")
            {
                try
                {
                    if (Comp.m_block != null && Comp.Render != null)
                    {
                        return Comp.GetRenderTextureName();
                    }
                }
                catch (NullReferenceException)
                {
                    return null;
                }
            }

            return OffscreenTextureName;
        }

        private float GetStringWidth(string text, MyFont font, float scale, float screenWidth)
        {
            return (font.MeasureString(text, scale, false).X + scale) * MyGuiConstants.FONT_SCALE / screenWidth;
        }

        private void CreateTexture()
        {
            if (!_textureCreated && TryGetTextureName() is string name)
            {
                _textureCreated = true;
                MyRenderProxy.CreateGeneratedTexture(name, Comp.m_textureSize.X, Comp.m_textureSize.Y, MyGeneratedTextureType.RGBA, 1, null, generateMipmaps: true, immediatelyReady: false);
                Comp.m_lastRenderLayers.Clear();
                CreatedTextures.Add(name);
                OffscreenTextureName = name;
            }
        }

        private void DestroyTexture()
        {
            if (_textureCreated && OffscreenTextureName != null)
            {
                _textureCreated = false;
                MyRenderProxy.DestroyGeneratedTexture(OffscreenTextureName);
                CreatedTextures.Remove(OffscreenTextureName);
                OffscreenTextureName = null;
            }
        }

        private string? TryGetTextureName() // texture name of the HUDSPRITE_ prefixed texture, not the lcd's texture
        {
            try
            {
                if (Comp.m_block != null && Comp.Render != null && Comp.GetRenderTextureName() is string lcdRtvName)
                {
                    return OFFSCREEN_TEX_PREFIX + lcdRtvName;
                }
                return null;
            }
            catch (NullReferenceException)
            {
                return null;
            }
        }

        public IUserGeneratedTexture? TryGetRenderTexture()
        {
            if (OffscreenTextureName is not null && MyManagers.FileTextures.TryGetTexture(OffscreenTextureName, out IUserGeneratedTexture texture) && texture.IsLoaded)
            {
                return texture;
            }
            return null;
        }

        public void Dispose()
        {
            DestroyTexture();
        }
    }
}
