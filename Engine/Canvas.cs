using System.Numerics;
namespace Kit;

public record CanvasOp(string Kind, string Color, float Width, float[] Args, string Text = "")
{
    public Matrix3x2 Matrix { get; init; } = Matrix3x2.Identity; public float Alpha { get; init; } = 1;
}
public sealed class Canvas2D(Node owner)
{
    public List<CanvasOp> Commands { get; } = [];
    public string Fill = "#000000", Stroke = "#000000";
    public float LineWidth = 1, FontSize = 14;
    public float Alpha = 1;
    Matrix3x2 matrix = Matrix3x2.Identity;
    void Transform(Matrix3x2 value)
    {
        var t = value * matrix;
        if (new[] { t.M11, t.M12, t.M21, t.M22, t.M31, t.M32 }.Any(x => !float.IsFinite(x) || Math.Abs(x) > 32768))
            throw new InvalidDataException("Canvas 变换越界");
        matrix = t;
    }
    void Emit(CanvasOp op) => Commands.Add(op with { Matrix = matrix, Alpha = Alpha });
    readonly Stack<(string, string, float, float, Matrix3x2, float)> saved = [];
    readonly List<float> path = [];
    public void Call(string method, object[] args)
    {
        float Value(object value) => value is double n && double.IsFinite(n) ? (float)Math.Clamp(n, -16384, 16384) : throw new InvalidDataException("Canvas 数值错误");
        float[] Numbers(int n)
        {
            if (args.Length < n)
                throw new InvalidDataException("Canvas 参数不足");
            return args.Take(n).Select(Value).ToArray();
        }
        if (method == "clearRect" && matrix.IsIdentity)
        {
            var r = Numbers(4);
            if (r[0] == 0 && r[1] == 0 && r[2] >= Style.Length(owner["width"], 300, 16, 300) && r[3] >= Style.Length(owner["height"], 150, 16, 150))
                Commands.Clear();
        }
        if (Commands.Count >= 2048)
            throw new InvalidDataException("Canvas 操作过多");
        switch (method)
        {
            case "translate":
                {
                    var a = Numbers(2);
                    Transform(Matrix3x2.CreateTranslation(a[0], a[1]));
                    break;
                }
            case "rotate":
                Transform(Matrix3x2.CreateRotation(Numbers(1)[0]));
                break;
            case "scale":
                {
                    var a = Numbers(2);
                    Transform(Matrix3x2.CreateScale(a[0], a[1]));
                    break;
                }
            case "resetTransform":
                matrix = Matrix3x2.Identity;
                break;
            case "fillRect":
            case "strokeRect":
            case "clearRect":
                Emit(new(method, method == "strokeRect" ? Stroke : Fill, LineWidth, Numbers(4)));
                break;
            case "fillText" when args.Length >= 3:
                Emit(new(method, Fill, FontSize, [Value(args[1]), Value(args[2])], args[0].ToString() ?? ""));
                break;
            case "beginPath":
                path.Clear();
                break;
            case "moveTo":
                path.Clear();
                path.AddRange(Numbers(2));
                break;
            case "lineTo":
                if (path.Count < 1024)
                    path.AddRange(Numbers(2));
                break;
            case "quadraticCurveTo":
            case "bezierCurveTo":
                {
                    if (path.Count < 2)
                        break;
                    bool cubic = method == "bezierCurveTo";
                    var a = Numbers(cubic ? 6 : 4);
                    var p0 = new Vector2(path[^2], path[^1]);
                    var p1 = new Vector2(a[0], a[1]);
                    var p2 = new Vector2(a[2], a[3]);
                    for (int j = 1; j <= 32 && path.Count < 1024; j++)
                    {
                        float t = j / 32f, u = 1 - t;
                        var pt = cubic ? u * u * u * p0 + 3 * t * u * u * p1 + 3 * t * t * u * p2 + t * t * t * new Vector2(a[4], a[5]) : u * u * p0 + 2 * t * u * p1 + t * t * p2;
                        path.Add(pt.X);
                        path.Add(pt.Y);
                    }
                    break;
                }
            case "closePath":
                if (path.Count >= 4 && path.Count < 1024)
                    path.AddRange(path.Take(2).ToArray());
                break;
            case "arc":
                {
                    var a = Numbers(5);
                    float span = Math.Clamp(a[4] - a[3], -MathF.Tau, MathF.Tau);
                    for (int i = 0; i <= 64 && path.Count < 1024; i++)
                    {
                        float t = a[3] + i * span / 64;
                        path.Add(a[0] + a[2] * MathF.Cos(t));
                        path.Add(a[1] + a[2] * MathF.Sin(t));
                    }
                    break;
                }
            case "stroke":
            case "fill":
                if (path.Count >= 4)
                    Emit(new(method, method == "stroke" ? Stroke : Fill, LineWidth, path.ToArray()));
                break;
            case "save":
                if (saved.Count < 64)
                    saved.Push((Fill, Stroke, LineWidth, FontSize, matrix, Alpha));
                break;
            case "restore":
                if (saved.TryPop(out var state))
                    (Fill, Stroke, LineWidth, FontSize, matrix, Alpha) = state;
                break;
            default:
                throw new InvalidDataException("未知 Canvas 调用 " + method);
        }
    }
}
