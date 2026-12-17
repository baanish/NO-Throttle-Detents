using System.Reflection;
using HarmonyLib;
using NuclearOptionDetents.Compatibility;
using NuclearOptionDetents.Core;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;

namespace NuclearOptionDetents.UI;

/// <summary>
/// Draws the detent line under the HUD throttle gauge by cloning the gauge's own label, so the text
/// inherits the game's font, material, and color instead of hardcoding a style that HUD changes would break.
/// The game shows either the 3D HUD's PhysicalThrottleGauge or the legacy canvas ThrottleGauge,
/// so the line follows whichever gauge label is active.
/// The clone is owned by this class: every failure path destroys it rather than leaving an orphan on the HUD.
/// </summary>
internal sealed class DetentHudIndicator(RuntimeController runtime)
{
    private const float DisplayRangeRetrySeconds = 0.25f;
    private static readonly FieldInfo? ThrottleLabelField =
        AccessTools.DeclaredField(typeof(ThrottleGauge), "throttleLabel");
    private static readonly FieldInfo? PhysicalThrottleLabelField =
        AccessTools.DeclaredField(typeof(PhysicalThrottleGauge), "throttleLabel");

    private FlightHud? _hud;
    private Aircraft? _displayAircraft;
    private ThrottleGauge? _displayGauge;
    private float _nextDisplayRangeProbeTime;
    private Transform? _anchor;
    private TMP_Text? _sourceLabel;
    private GameObject? _indicatorObject;
    private TMP_Text? _indicatorLabel;
    private DetentIndicator _lastIndicator;
    private (TMP_FontAsset Font, Material Material, Color Color, FontStyles Style, float Size, Vector3 Scale)? _lastStyle;

    /// <summary>False when the game build no longer exposes the throttle label with the expected type; the plugin then runs without a HUD indicator.</summary>
    public bool IsAvailable =>
        ThrottleLabelField is not null && ThrottleLabelField.FieldType == typeof(TextMeshProUGUI);

    /// <summary>Syncs the gauge dry display range and renders the detent label for this frame.</summary>
    public void Update()
    {
        var hud = SceneSingleton<FlightHud>.i;
        SyncThrottleDisplayRange(hud);

        var indicator = runtime.Indicator;
        if (!IsAvailable || !indicator.Visible)
        {
            SetVisible(false);
            return;
        }

        if (hud == null || !EnsureLabel(hud))
        {
            Reset();
            return;
        }

        if (indicator != _lastIndicator)
        {
            _indicatorLabel!.text = indicator.ToString();
            _lastIndicator = indicator;
        }

        UpdateStyleAndPosition();
        SetVisible(_sourceLabel!.enabled && _sourceLabel.gameObject.activeInHierarchy);
    }

    private void SyncThrottleDisplayRange(FlightHud? hud)
    {
        var aircraft = runtime.LocalAircraft;
        if (ReferenceEquals(aircraft, null))
        {
            _displayAircraft = null;
            _displayGauge = null;
            return;
        }

        if (hud == null)
        {
            runtime.SetCustomThrottleDisplayRange(aircraft, null);
            return;
        }

        if (ReferenceEquals(_displayAircraft, aircraft) && _displayGauge != null &&
            (runtime.HasCustomThrottleDisplayRange(aircraft) || Time.unscaledTime < _nextDisplayRangeProbeTime))
        {
            return;
        }

        var gauge = hud.GetComponentInChildren<ThrottleGauge>(true);
        if (gauge != null)
        {
            _displayAircraft = aircraft;
            _displayGauge = gauge;
            if (ThrottleGaugeData.TryGetDryDisplayRange(gauge, out var start, out var end))
            {
                _nextDisplayRangeProbeTime = 0f;
                runtime.SetCustomThrottleDisplayRange(aircraft, (start, end));
                return;
            }
        }

        _nextDisplayRangeProbeTime = Time.unscaledTime + DisplayRangeRetrySeconds;
        runtime.SetCustomThrottleDisplayRange(aircraft, null);
    }

    /// <summary>Destroys the clone and forgets every cached reference, leaving the HUD exactly as vanilla left it.</summary>
    public void Reset()
    {
        if (_indicatorObject != null)
        {
            UnityEngine.Object.Destroy(_indicatorObject);
        }

        _hud = null;
        _displayAircraft = null;
        _displayGauge = null;
        _nextDisplayRangeProbeTime = 0f;
        _anchor = null;
        _sourceLabel = null;
        _indicatorObject = null;
        _indicatorLabel = null;
        _lastIndicator = default;
        _lastStyle = null;
    }

    /// <summary>Rebuilds the clone whenever any cached HUD object has been destroyed or replaced; false means the HUD is not ready and nothing should be drawn.</summary>
    private bool EnsureLabel(FlightHud hud)
    {
        if (ReferenceEquals(_hud, hud) && _anchor != null && _sourceLabel != null &&
            _sourceLabel.gameObject.activeInHierarchy && _indicatorObject != null && _indicatorLabel != null)
        {
            return true;
        }

        TMP_Text? source = null;
        Transform? anchor = null;
        var gauge = hud.GetComponentInChildren<ThrottleGauge>(true);
        if (gauge != null && ThrottleLabelField?.GetValue(gauge) is TextMeshProUGUI legacy && legacy != null &&
            legacy.gameObject.activeInHierarchy)
        {
            source = legacy;
            anchor = hud.GetHUDCenter();
        }
        else if (SceneSingleton<PhysicalHUDRoot>.i is { } physicalHud && physicalHud != null &&
                 physicalHud.GetComponentInChildren<PhysicalThrottleGauge>() is { } physicalGauge &&
                 PhysicalThrottleLabelField?.GetValue(physicalGauge) is TextMeshPro physical && physical != null)
        {
            source = physical;
            anchor = physical.transform.parent;
        }

        if (source == null || anchor == null)
        {
            return false;
        }

        if (ReferenceEquals(_hud, hud) && ReferenceEquals(_sourceLabel, source) && _indicatorObject != null && _indicatorLabel != null)
        {
            return true;
        }

        Reset();
        _hud = hud;
        _anchor = anchor;
        _sourceLabel = source;
        _indicatorObject = UnityEngine.Object.Instantiate(source.gameObject, anchor);
        _indicatorObject.name = "NuclearOptionDetents_HudIndicator";
        _indicatorLabel = _indicatorObject.GetComponent<TMP_Text>();
        if (_indicatorLabel == null)
        {
            Reset();
            return false;
        }

        _indicatorLabel.raycastTarget = false;
        _indicatorLabel.enabled = true;
        _indicatorLabel.richText = false;
        _indicatorLabel.enableAutoSizing = false;
        _indicatorLabel.textWrappingMode = TextWrappingModes.NoWrap;
        _indicatorLabel.overflowMode = TextOverflowModes.Overflow;
        _indicatorLabel.alignment = TextAlignmentOptions.Center;

        if (source is TextMeshProUGUI)
        {
            var rect = _indicatorObject.GetComponent<RectTransform>();
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(300f, 60f);
            _indicatorObject.transform.localRotation = Quaternion.identity;
        }
        return true;
    }

    /// <summary>Re-applies the source label's style only when it changed, and parks the line just below the gauge so it tracks HUD scaling.</summary>
    private void UpdateStyleAndPosition()
    {
        var source = _sourceLabel!;
        var label = _indicatorLabel!;

        var font = source.font;
        var material = source.fontSharedMaterial;
        var color = source.color;
        var fontStyle = source.fontStyle;
        var physical = source is TextMeshPro;
        var fontSize = physical ? source.fontSize * 0.65f : Mathf.Max(12f, source.fontSize * 0.65f);
        var sourceScale = source.transform.localScale;
        if (_lastStyle is not { } last || !ReferenceEquals(last.Font, font) || !ReferenceEquals(last.Material, material) ||
            last.Color != color || last.Style != fontStyle || last.Size != fontSize || last.Scale != sourceScale)
        {
            label.font = font;
            label.fontSharedMaterial = material;
            label.color = color;
            label.fontStyle = fontStyle;
            label.fontSize = fontSize;
            label.transform.localScale = sourceScale;
            _lastStyle = (font, material, color, fontStyle, fontSize, sourceScale);
        }

        var sourcePosition = _anchor!.InverseTransformPoint(source.transform.position);
        var drop = physical ? source.rectTransform.rect.height * source.transform.localScale.y : Mathf.Max(22f, fontSize);
        var labelPosition = sourcePosition + new Vector3(0f, -drop, 0f);
        if (label.transform.localPosition != labelPosition)
        {
            label.transform.localPosition = labelPosition;
        }
    }

    private void SetVisible(bool visible)
    {
        if (_indicatorObject != null && _indicatorObject.activeSelf != visible)
        {
            _indicatorObject.SetActive(visible);
        }
    }
}
