using System.Drawing;
using System.Globalization;
using System.Text;

namespace LidarSlam.Core;

internal sealed class LidarScanParser
{
    private const double MaxRangeMillimeters = 6500;
    private const int MaxLineLength = 256;
    private const int MaxPreviewLength = 60;
    private readonly char[] _line = new char[MaxLineLength];
    private readonly List<PointF> _scan = [];
    private int _lineLength;
    private double? _previousAngle;
    private bool _discardingLine;

    public event Action<IReadOnlyList<PointF>>? ScanCompleted;
    public event Action<string>? ProtocolError;

    public void Process(ReadOnlySpan<char> characters)
    {
        foreach (var character in characters)
        {
            ProcessCharacter(character);
        }
    }

    private void ProcessCharacter(char character)
    {
        if (character == '\n')
        {
            if (!_discardingLine)
            {
                ProcessLine(_line.AsSpan(0, _lineLength));
            }

            _lineLength = 0;
            _discardingLine = false;
        }
        else if (_discardingLine)
        {
            return;
        }
        else if (IsSerialNoise(character))
        {
            return;
        }
        else if (_lineLength < MaxLineLength)
        {
            _line[_lineLength++] = character;
        }
        else
        {
            _lineLength = 0;
            _discardingLine = true;
            ProtocolError?.Invoke("linha excede 256 caracteres");
        }
    }

    // NUL, CR solto, DEL e BOM vindos do USB/CDC não fazem parte da amostra CSV e não devem invalidá-la.
    private static bool IsSerialNoise(char character) =>
        character < ' ' || character == '\u007F' || character == '\uFEFF';

    private void ProcessLine(ReadOnlySpan<char> line)
    {
        line = line.Trim();
        if (line.IsEmpty)
        {
            return;
        }

        var separator = line.IndexOfAny(',', ':');
        if (separator < 0 ||
            line[(separator + 1)..].IndexOfAny(',', ':') >= 0 ||
            !double.TryParse(line[..separator].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var angle) ||
            !double.TryParse(
                line[(separator + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var distanceMillimeters) ||
            !double.IsFinite(angle) || !double.IsFinite(distanceMillimeters) ||
            angle < 0 || angle >= 360)
        {
            var preview = line.Length > MaxPreviewLength ? line[..MaxPreviewLength] : line;
            var truncated = line.Length > MaxPreviewLength ? "…" : string.Empty;
            ProtocolError?.Invoke(
                $"'{EscapeForDisplay(preview)}{truncated}' " +
                "(esperado ângulo_graus,distância_mm ou ângulo_graus:distância_mm)");
            return;
        }

        if (_previousAngle is double previousAngle &&
            ((previousAngle > 270 && angle < 90) || (previousAngle < 90 && angle > 270)))
        {
            if (_scan.Count > 0)
            {
                ScanCompleted?.Invoke(_scan.ToArray());
            }

            _scan.Clear();
        }

        _previousAngle = angle;
        if (distanceMillimeters <= 0 || distanceMillimeters > MaxRangeMillimeters)
        {
            return;
        }

        var distanceMeters = distanceMillimeters / 1000;
        var radians = angle * Math.PI / 180;
        _scan.Add(new PointF(
            (float)(distanceMeters * Math.Cos(radians)),
            (float)(distanceMeters * Math.Sin(radians))));
    }

    // A mensagem de erro precisa mostrar caracteres invisíveis que invalidaram a linha.
    private static string EscapeForDisplay(ReadOnlySpan<char> line)
    {
        StringBuilder? builder = null;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (!IsInvisible(character))
            {
                builder?.Append(character);
                continue;
            }

            builder ??= new StringBuilder(line.Length + 8).Append(line[..index]);
            builder.Append($"\\u{(int)character:X4}");
        }

        return builder?.ToString() ?? line.ToString();
    }

    private static bool IsInvisible(char character) =>
        char.IsControl(character) ||
        (char.IsWhiteSpace(character) && character != ' ') ||
        char.GetUnicodeCategory(character) == UnicodeCategory.Format;
}
