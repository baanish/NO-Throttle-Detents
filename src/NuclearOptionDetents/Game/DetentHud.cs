using NuclearOption.PhysicalHUD;
using NuclearOptionDetents.Core;
using TMPro;
using UnityEngine;

namespace NuclearOptionDetents.Game;

/// <summary>
/// Shows the detent holding the throttle below the HUD's throttle gauge. The line is a copy of the gauge's own label, so
/// it always has the game's style.
/// </summary>
internal sealed class DetentHud
{
    private FlightHud? _hud;

    /// <summary>The gauge label the line copies: the 3D HUD's, or the flight HUD's when that one shows.</summary>
    private TMP_Text? _source;
    private TMP_Text? _line;
    private HeldDetent? _shown;

    public void Show(HeldDetent? detent)
    {
        if (detent is not { } held)
        {
            SetVisible(false);
            return;
        }

        var hud = SceneSingleton<FlightHud>.i;
        if (hud == null || hud != _hud || _line == null || _source == null || !_source.gameObject.activeInHierarchy)
        {
            FollowActiveGauge(hud);
        }

        if (_line == null || _source == null)
        {
            return;
        }

        if (held != _shown)
        {
            _line.text = held.ToString();
            _shown = held;
        }

        CopyStyle(_source, _line);
        SetVisible(_source.enabled && _source.gameObject.activeInHierarchy);
    }

    /// <summary>Removes the line from the HUD.</summary>
    public void Remove()
    {
        if (_line != null)
        {
            UnityEngine.Object.Destroy(_line.gameObject);
        }

        _source = _line = null;
        _shown = null;
    }

    private void FollowActiveGauge(FlightHud? hud)
    {
        _hud = hud;
        var (source, parent) = FindGaugeLabel(hud);
        if (source != null && source == _source && _line != null)
        {
            return;
        }

        Remove();
        if (source == null || parent == null)
        {
            return;
        }

        var copy = UnityEngine.Object.Instantiate(source.gameObject, parent);
        copy.name = "NuclearOptionDetents_HudIndicator";
        _source = source;
        _line = copy.GetComponent<TMP_Text>();
        _line.raycastTarget = false;
        _line.enabled = true;
        _line.richText = false;
        _line.enableAutoSizing = false;
        _line.textWrappingMode = TextWrappingModes.NoWrap;
        _line.overflowMode = TextOverflowModes.Overflow;
        _line.alignment = TextAlignmentOptions.Center;
        if (source is TextMeshProUGUI)
        {
            var rect = _line.rectTransform;
            rect.pivot = rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(300f, 60f);
            rect.localRotation = Quaternion.identity;
        }
    }

    private static (TMP_Text? Label, Transform? Parent) FindGaugeLabel(FlightHud? hud)
    {
        if (hud == null)
        {
            return default;
        }

        var gauge = hud.GetComponentInChildren<ThrottleGauge>(true);
        if (gauge != null && gauge.throttleLabel != null && gauge.throttleLabel.gameObject.activeInHierarchy)
        {
            return (gauge.throttleLabel, hud.GetHUDCenter());
        }

        var physicalHud = SceneSingleton<PhysicalHUDRoot>.i;
        var physicalGauge = physicalHud != null ? physicalHud.GetComponentInChildren<PhysicalThrottleGauge>() : null;
        return physicalGauge != null && physicalGauge.throttleLabel != null
            ? (physicalGauge.throttleLabel, physicalGauge.throttleLabel.transform.parent)
            : default;
    }

    /// <summary>Follows the label's theme and size settings, which can change in flight. TextMeshPro ignores equal values.</summary>
    private static void CopyStyle(TMP_Text source, TMP_Text line)
    {
        var physical = source is TextMeshPro;
        line.font = source.font;
        line.fontSharedMaterial = source.fontSharedMaterial;
        line.color = source.color;
        line.fontStyle = source.fontStyle;
        line.fontSize = physical ? source.fontSize * 0.65f : Mathf.Max(12f, source.fontSize * 0.65f);

        var label = source.transform;
        var drop = physical ? source.rectTransform.rect.height * label.localScale.y : Mathf.Max(22f, line.fontSize);
        line.transform.localScale = label.localScale;
        line.transform.localPosition = line.transform.parent.InverseTransformPoint(label.position) + new Vector3(0f, -drop, 0f);
    }

    private void SetVisible(bool visible)
    {
        if (_line != null && _line.gameObject.activeSelf != visible)
        {
            _line.gameObject.SetActive(visible);
        }
    }
}
