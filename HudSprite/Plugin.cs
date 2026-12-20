using HarmonyLib;
using HudSprite.Config;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI.Ingame;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using VRage.FileSystem;
using VRage.Plugins;

namespace HudSprite;

public partial class Plugin : IPlugin
{
    const string HUDLCD_TAG = "hudlcd";
    public const string OFFSCREEN_TEX_PREFIX = "HUDSPRITE_";
    static readonly char[] _newline = ['\n'];

    public static HudSpriteSettings Settings = null!;

    public Plugin()
    {
        Settings = HudSpriteSettings.LoadOrCreate(Path.Combine(MyFileSystem.UserDataPath, "Storage", "HudSpriteSettings.json"));
    }

    public void Init(object gameInstance)
    {
        new Harmony(GetType().FullName).PatchAll(Assembly.GetExecutingAssembly());
    }

    public void OpenConfigDialog() => MyGuiSandbox.AddScreen(new GuiScreenHudSpriteConfig(Settings));

    private int _lastLcdGather = -1;
    private readonly List<MyTextPanelComponent> _lcdsToRemove = [];
    private static readonly HashSet<long> _blocksToNotDraw = [];

    public void Update()
    {
        if (MySession.Static is null || !MySession.Static.Ready || !Settings.Enabled)
        {
            ClearLcds();
            _lastLcdGather = -1;
            return;
        }

        if (MySession.Static.ControlledEntity is MyCockpit cockpit)
        {
            if (MySession.Static.GameplayFrameCounter - 100 > _lastLcdGather)
            {
                GatherNewLcds(cockpit.CubeGrid);
                _lastLcdGather = MySession.Static.GameplayFrameCounter;
            }
        }
        else
        {
            if (MySession.Static.GameplayFrameCounter - 100 > _lastLcdGather)
            {
                foreach (var entity in MyEntities.GetEntities())
                {
                    if (entity is MyCubeGrid grid)
                    {
                        GatherNewLcds(grid, rangeOnly: true);
                    }
                }

                _lastLcdGather = MySession.Static.GameplayFrameCounter;
            }
        }

        if (Surfaces.Count > 0)
        {
            // update surfaces
            bool update10 = MySession.Static.GameplayFrameCounter % 10 == 0;
            foreach (var data in Surfaces.Values)
            {
                if (!data.Update(update10))
                {
                    _lcdsToRemove.Add(data.Comp);
                }
            }

            // remove invalid lcds
            for (int i = _lcdsToRemove.Count - 1; i >= 0; i--)
            {
                if (Surfaces.TryRemove(_lcdsToRemove[i], out var data))
                {
                    data.Dispose();
                }
                _lcdsToRemove.RemoveAt(i);
            }
        }
    }

    public static readonly ConcurrentDictionary<MyTextPanelComponent, HudSpriteSurface> Surfaces = [];
    public static readonly HashSet<string> CreatedTextures = [];

    private static void GatherNewLcds(MyCubeGrid grid, bool rangeOnly = false)
    {
        foreach (var block in grid.GetFatBlocks<MyTerminalBlock>())
        {
            if (block is not IMyTextSurfaceProvider surfaceProvider)
            {
                continue;
            }

            if (block is MyTextPanel panel && TryGetTagSurfaceIndex(panel.PublicTitle.ToString(), false, out int titleSurfaceIndex) && titleSurfaceIndex == 0)
            {
                TryAddSurface(surfaceProvider, 0, rangeOnly);
                continue;
            }

            int surfaceCount = Math.Max(1, surfaceProvider.SurfaceCount);
            if (TryGetTagSurfaceIndex(block.CustomName.ToString(), Settings.ScanAllText, out int nameSurfaceIndex))
            {
                if (nameSurfaceIndex < surfaceCount)
                {
                    TryAddSurface(surfaceProvider, nameSurfaceIndex, rangeOnly);
                }
            }

            string[] lines = block.CustomData.ToLower().Split(_newline, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line) || !TryGetTagSurfaceIndex(line, Settings.ScanAllText, out int surfaceIndex))
                    continue;

                if (surfaceIndex >= surfaceCount)
                    continue;

                TryAddSurface(surfaceProvider, surfaceIndex, rangeOnly);
            }
        }

        static bool TryAddSurface(IMyTextSurfaceProvider surfaceProvider, int surfaceIndex, bool rangeOnly)
        {
            if (surfaceProvider.GetSurface(surfaceIndex) is not MyTextPanelComponent surface)
                return false;

            if (Surfaces.ContainsKey(surface))
                return false;

            var data = new HudSpriteSurface(surfaceProvider, surface, surfaceIndex);
            if (!data.UpdateSettings() || rangeOnly && !data.HasRange)
            {
                data.Dispose();
                return false;
            }

            Surfaces.TryAdd(surface, data);
            return true;
        }
    }

    /// <summary>
    /// Finds the hudlcd tag in <paramref name="text"/> and reads the optional surface number that follows it
    /// (e.g. "hudlcd2:..." targets surface 2). A tag without a number targets surface 0.
    /// </summary>
    /// <param name="text">Lowercase text to search.</param>
    /// <param name="scanAll">True to find the tag anywhere in the text, false to require it at the start.</param>
    /// <returns>False if no valid tag is found.</returns>
    internal static bool TryGetTagSurfaceIndex(string text, bool scanAll, out int surfaceIndex)
    {
        surfaceIndex = 0;
        int tagIndex = scanAll
            ? text.IndexOf(HUDLCD_TAG, StringComparison.Ordinal)
            : (text.StartsWith(HUDLCD_TAG, StringComparison.Ordinal) ? 0 : -1);
        if (tagIndex < 0)
            return false;

        int start = tagIndex + HUDLCD_TAG.Length;
        int end = start;
        while (end < text.Length && text[end] >= '0' && text[end] <= '9')
            end++;

        return end == start || int.TryParse(text.Substring(start, end - start), out surfaceIndex);
    }

    private static void ClearLcds()
    {
        if (Surfaces.Count > 0)
        {
            Surfaces.Values.ForEach(i => i.Dispose());
            Surfaces.Clear();
        }
    }

    /// <summary>
    /// Overrides the draw state of a text panel surface.
    /// </summary>
    /// <param name="blockId">Entity id of the block.</param>
    /// <param name="shouldDraw">True by default, set false to disable hud visibility for surfaces owned by this block.</param>
    public static void SetDrawState(long blockId, bool shouldDraw)
    {
        if (!shouldDraw)
        {
            _blocksToNotDraw.Add(blockId);
        }
        else
        {
            _blocksToNotDraw.Remove(blockId);
        }
    }

    public void Dispose()
    {
        ClearLcds();
    }
}
