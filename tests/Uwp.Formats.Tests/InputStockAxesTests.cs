using System.Collections.Generic;
using System.Linq;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Player;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// The built-in <c>Input</c> axis table (used when a game ships no InputManager) must agree with the stock InputManager
/// the bundles carry. Loaded InputManager data uses 0-based axis indices (0 = X, 1 = Y, 2 = scroll), so the stock table
/// uses the same convention.
/// </summary>
public class InputStockAxesTests
{
    private static List<UE.InputAxisDefinition> AxesOf(string bundleName)
    {
        string path = TestBundles.Require(bundleName);
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        return loader.GetGlobalManagers().InputAxes.ToList();
    }

    private static string Joystick(UE.InputAxisDefinition d, bool withDead) =>
        $"{d.name}|{d.type}|axis={d.axis}|joy={d.joyNum}|invert={d.invert}" +
        (withDead ? $"|dead={d.dead}" : string.Empty) + $"|sens={d.sensitivity}|grav={d.gravity}";

    private static string Key(UE.InputAxisDefinition d) =>
        $"{d.name}|{d.type}|pos={d.positiveButton}|neg={d.negativeButton}|altPos={d.altPositiveButton}|altNeg={d.altNegativeButton}" +
        $"|axis={d.axis}|snap={d.snap}|sens={d.sensitivity}|grav={d.gravity}|dead={d.dead}";

    private static string JoystickOf(IEnumerable<UE.InputAxisDefinition> axes, string name, bool withDead) =>
        string.Join("\n", axes.Where(d => d.name == name && d.type == UE.InputAxisType.JoystickAxis).Select(d => Joystick(d, withDead)));

    // angry-bots and paper-moon both carry the stock Horizontal and Vertical joystick entries with dead 0.19.
    [SkippableTheory]
    [InlineData("angry-bots.unity3d")]
    [InlineData("blurst.com__paper-moon__paper-moon.unity3d")]
    public void StockJoystickHorizontalAndVertical_MatchStockBundle(string bundleName)
    {
        List<UE.InputAxisDefinition> real = AxesOf(bundleName);
        List<UE.InputAxisDefinition> stock = UE.Input.StockAxes().ToList();

        foreach (string name in new[] { "Horizontal", "Vertical" })
        {
            Assert.False(string.IsNullOrEmpty(JoystickOf(real, name, true)), $"{bundleName} has no joystick {name}");
            Assert.Equal(JoystickOf(real, name, true), JoystickOf(stock, name, true));
        }
    }

    // BOXGAME's stock Horizontal joystick matches the table. Its Vertical joystick entry stores dead 0.019 where the
    // other stock bundles store 0.19; that is pinned here so the difference stays visible, and the table keeps 0.19.
    [SkippableFact]
    public void StockJoystickHorizontal_MatchesBoxgame_AndBoxgameVerticalDeadIsTenTimesSmaller()
    {
        List<UE.InputAxisDefinition> real = AxesOf("www.kongregate.com__boxgame.unity3d");
        List<UE.InputAxisDefinition> stock = UE.Input.StockAxes().ToList();

        Assert.Equal(JoystickOf(real, "Horizontal", true), JoystickOf(stock, "Horizontal", true));
        Assert.Equal(JoystickOf(real, "Vertical", false), JoystickOf(stock, "Vertical", false));
        Assert.Equal(0.019f, real.Single(d => d.name == "Vertical" && d.type == UE.InputAxisType.JoystickAxis).dead);
    }

    [SkippableFact]
    public void StockKeyHorizontalAndVertical_MatchBoxgameInputManager()
    {
        List<UE.InputAxisDefinition> real = AxesOf("www.kongregate.com__boxgame.unity3d");
        List<UE.InputAxisDefinition> stock = UE.Input.StockAxes().ToList();

        foreach (string name in new[] { "Horizontal", "Vertical" })
        {
            // First key entry of each name. BOXGAME's second Vertical (up/down, axis 4) is not part of the stock table.
            UE.InputAxisDefinition expected = real.First(d => d.name == name && d.type == UE.InputAxisType.KeyOrMouseButton);
            UE.InputAxisDefinition actual = stock.First(d => d.name == name && d.type == UE.InputAxisType.KeyOrMouseButton);
            Assert.Equal(Key(expected), Key(actual));
        }
    }

    [SkippableFact]
    public void StockMouseAxes_UseBundleAxisIndices()
    {
        List<UE.InputAxisDefinition> real = AxesOf("angry-bots.unity3d");
        List<UE.InputAxisDefinition> stock = UE.Input.StockAxes().ToList();

        foreach (string name in new[] { "Mouse X", "Mouse Y", "Mouse ScrollWheel" })
        {
            UE.InputAxisDefinition expected = real.First(d => d.name == name);
            UE.InputAxisDefinition actual = stock.First(d => d.name == name);
            Assert.Equal(expected.axis, actual.axis);
            Assert.Equal(expected.type, actual.type);
        }
    }
}
