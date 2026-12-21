using System.Text;
using System.Text.Json;
using DroidDesk.Contracts.v1;

namespace DroidDesk.Windows.SessionAgent;

/// <summary>
/// Parses and validates incoming WebRTC DataChannel JSON input messages
/// into <see cref="RemoteInputEventDto"/> instances with strict schema allowlists.
/// </summary>
public static class RemoteInputMessageParser
{
    public const int DefaultMaxMessageBytes = 4096;
    public const int MinVirtualKeyCode = 1;
    public const int MaxVirtualKeyCode = 254;
    public const int MaxScrollDelta = 1200;

    private static readonly HashSet<string> MousePointerProperties = new(StringComparer.Ordinal)
        { "sessionId", "type", "x", "y", "seq" };
    private static readonly HashSet<string> MouseButtonProperties = new(StringComparer.Ordinal)
        { "sessionId", "type", "x", "y", "button", "seq" };
    private static readonly HashSet<string> ScrollProperties = new(StringComparer.Ordinal)
        { "sessionId", "type", "x", "y", "deltaY", "seq" };
    private static readonly HashSet<string> KeyProperties = new(StringComparer.Ordinal)
        { "sessionId", "type", "keyCode", "isDown", "seq" };

    public static bool TryParseAndValidate(
        string? json,
        Guid expectedSessionId,
        int displayWidth,
        int displayHeight,
        out RemoteInputEventDto? result,
        int maxMessageBytes = DefaultMaxMessageBytes)
    {
        return TryParseAndValidate(
            json,
            expectedSessionId,
            displayWidth,
            displayHeight,
            out result,
            out _,
            maxMessageBytes);
    }

    public static bool TryParseAndValidate(
        string? json,
        Guid expectedSessionId,
        int displayWidth,
        int displayHeight,
        out RemoteInputEventDto? result,
        out long? sequenceNumber,
        int maxMessageBytes = DefaultMaxMessageBytes)
    {
        result = null;
        sequenceNumber = null;

        if (string.IsNullOrWhiteSpace(json) || expectedSessionId == Guid.Empty)
        {
            return false;
        }

        if (displayWidth <= 0 || displayHeight <= 0 || maxMessageBytes <= 0)
        {
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > maxMessageBytes)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            // Reject duplicate keys in JSON object.
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prop in root.EnumerateObject())
            {
                if (!seenKeys.Add(prop.Name))
                {
                    return false;
                }
            }

            if (!root.TryGetProperty("sessionId", out var sessionIdProp) ||
                sessionIdProp.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(sessionIdProp.GetString(), out var sessionId) ||
                sessionId != expectedSessionId)
            {
                return false;
            }

            if (root.TryGetProperty("seq", out var seqProp))
            {
                if (seqProp.ValueKind != JsonValueKind.Number ||
                    !seqProp.TryGetInt64(out var seq) ||
                    seq < 0)
                {
                    return false;
                }
                sequenceNumber = seq;
            }

            if (!root.TryGetProperty("type", out var typeProp) ||
                typeProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var type = typeProp.GetString();
            var allowedKeys = type switch
            {
                "mouse_move" or "mouse_double_click" => MousePointerProperties,
                "mouse_click" or "mouse_down" or "mouse_up" => MouseButtonProperties,
                "scroll" => ScrollProperties,
                "key" => KeyProperties,
                _ => null
            };

            if (allowedKeys is null || !seenKeys.IsSubsetOf(allowedKeys))
            {
                return false;
            }

            return type switch
            {
                "mouse_move" => TryParsePointer(root, sessionId, RemoteInputType.MouseMove, displayWidth, displayHeight, out result),
                "mouse_click" => TryParseMouseClick(root, sessionId, displayWidth, displayHeight, out result),
                "mouse_double_click" => TryParsePointer(root, sessionId, RemoteInputType.DoubleClick, displayWidth, displayHeight, out result),
                "mouse_down" => TryParseLeftButtonState(root, sessionId, RemoteInputType.LeftDown, displayWidth, displayHeight, out result),
                "mouse_up" => TryParseLeftButtonState(root, sessionId, RemoteInputType.LeftUp, displayWidth, displayHeight, out result),
                "scroll" => TryParseScroll(root, sessionId, displayWidth, displayHeight, out result),
                "key" => TryParseKey(root, sessionId, out result),
                _ => false
            };
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseMouseClick(
        JsonElement root,
        Guid sessionId,
        int displayWidth,
        int displayHeight,
        out RemoteInputEventDto? result)
    {
        result = null;
        if (!root.TryGetProperty("button", out var btnProp) || btnProp.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var inputType = btnProp.GetString() switch
        {
            "left" => RemoteInputType.LeftClick,
            "right" => RemoteInputType.RightClick,
            _ => (RemoteInputType)0
        };

        if (inputType == 0)
        {
            return false;
        }

        return TryParsePointer(root, sessionId, inputType, displayWidth, displayHeight, out result);
    }

    private static bool TryParseLeftButtonState(
        JsonElement root,
        Guid sessionId,
        RemoteInputType inputType,
        int displayWidth,
        int displayHeight,
        out RemoteInputEventDto? result)
    {
        result = null;
        if (!root.TryGetProperty("button", out var btnProp) ||
            btnProp.ValueKind != JsonValueKind.String ||
            !string.Equals(btnProp.GetString(), "left", StringComparison.Ordinal))
        {
            return false;
        }

        return TryParsePointer(root, sessionId, inputType, displayWidth, displayHeight, out result);
    }

    private static bool TryParsePointer(
        JsonElement root,
        Guid sessionId,
        RemoteInputType inputType,
        int displayWidth,
        int displayHeight,
        out RemoteInputEventDto? result)
    {
        result = null;
        if (!TryGetNormalizedCoord(root, "x", out var normX) ||
            !TryGetNormalizedCoord(root, "y", out var normY))
        {
            return false;
        }

        int pixelX = (int)Math.Round(normX * Math.Max(0, displayWidth - 1));
        int pixelY = (int)Math.Round(normY * Math.Max(0, displayHeight - 1));

        result = new RemoteInputEventDto
        {
            SessionId = sessionId,
            InputType = inputType,
            X = Math.Clamp(pixelX, 0, displayWidth - 1),
            Y = Math.Clamp(pixelY, 0, displayHeight - 1)
        };
        return true;
    }

    private static bool TryParseScroll(
        JsonElement root,
        Guid sessionId,
        int displayWidth,
        int displayHeight,
        out RemoteInputEventDto? result)
    {
        result = null;
        if (!root.TryGetProperty("deltaY", out var deltaProp) ||
            deltaProp.ValueKind != JsonValueKind.Number ||
            !deltaProp.TryGetInt32(out var deltaY) ||
            deltaY == 0 ||
            deltaY < -MaxScrollDelta ||
            deltaY > MaxScrollDelta)
        {
            return false;
        }

        if (!TryParsePointer(root, sessionId, RemoteInputType.Scroll, displayWidth, displayHeight, out var pointer))
        {
            return false;
        }

        result = pointer! with { ScrollDelta = deltaY };
        return true;
    }

    private static bool TryParseKey(
        JsonElement root,
        Guid sessionId,
        out RemoteInputEventDto? result)
    {
        result = null;
        if (!root.TryGetProperty("keyCode", out var keyProp) ||
            keyProp.ValueKind != JsonValueKind.Number ||
            !keyProp.TryGetInt32(out var keyCode) ||
            keyCode < MinVirtualKeyCode ||
            keyCode > MaxVirtualKeyCode)
        {
            return false;
        }

        if (!root.TryGetProperty("isDown", out var downProp) ||
            (downProp.ValueKind != JsonValueKind.True && downProp.ValueKind != JsonValueKind.False))
        {
            return false;
        }

        result = new RemoteInputEventDto
        {
            SessionId = sessionId,
            InputType = downProp.GetBoolean() ? RemoteInputType.KeyDown : RemoteInputType.KeyUp,
            VirtualKeyCode = keyCode
        };
        return true;
    }

    private static bool TryGetNormalizedCoord(JsonElement root, string name, out double value)
    {
        value = 0;
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Number)
        {
            return false;
        }

        if (!prop.TryGetDouble(out value))
        {
            return false;
        }

        return double.IsFinite(value) && value >= 0.0 && value <= 1.0;
    }
}
