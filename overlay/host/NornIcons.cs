using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NornOverlayHost;

// Own silhouettes for every gear class, play style and material: the overlay has no picture of each weapon.
public static class NornIcons
{
    // Drawn in a 48 x 48 box, then turned by the angle
    private static readonly Dictionary<string, (double angle, string path)> Shapes = new()
    {
        ["Short Blade"] = (45, "M24,4 L29,13 L28,30 L20,30 L19,13 Z M23.2,12 L23.2,27 L24.8,27 L24.8,12 Z M14,31 L34,31 L32,35 L16,35 Z M21.5,36 L26.5,36 L26.5,45 L21.5,45 Z"),
        ["Long Blade"] = (45, "M28,-3 C31,10 30,22 27.5,33 L21.5,33 C23.5,22 24,10 28,-3 Z M18,34 L31,34 L31,37 L18,37 Z M22,38 L26.5,38 L25.5,51 L21,51 Z"),
        ["Buster Blade"] = (45, "M14,3 L31,-2 L35,4 L35,33 L16,33 L12,27 Z M18,8 L18,27 L21,27 L21,7 Z M20,35 L30,35 L30,38 L27.5,38 L27.5,49 L22.5,49 L22.5,38 L20,38 Z"),
        ["Boost Hammer"] = (45, "M8,0 L33,0 L38,5 L38,14 L33,19 L8,19 Z M12,4 L12,15 L16,15 L16,4 Z M40,3 L45,1 L45,18 L40,16 Z M21.5,21 L26.5,21 L26.5,50 L21.5,50 Z"),
        ["Charge Spear"] = (45, "M24,-6 L32,12 L28,20 L20,20 L16,12 Z M23.2,4 L23.2,16 L24.8,16 L24.8,4 Z M17,22 L31,22 L28,26 L20,26 Z M22,27 L26,27 L26,54 L22,54 Z"),
        ["Variant Scythe"] = (30, "M30,4 L34,4 L34,50 L30,50 Z M36,2 C20,-3 6,4 1,22 C9,13 20,11 36,13 Z"),
        ["Sniper"] = (-18, "M0,22 L30,22 L30,26 L0,26 Z M12,15 L27,15 L27,19 L12,19 Z M29,20 L40,20 L48,23 L48,33 L43,33 L38,29 L35,29 L33,36 L28,36 L29,28 Z M5,27 L8,27 L6,35 L3,35 Z"),
        ["Assault"] = (-18, "M1,19 L14,19 L14,23 L1,23 Z M14,15 L38,15 L38,18 L47,20 L47,30 L42,30 L38,26 L34,26 L33,35 L28,35 L28,26 L24,26 L21,38 L14,36 L17,26 L14,26 Z M19,19 L19,21 L33,21 L33,19 Z"),
        ["Blast"] = (-18, "M2,10 L12,13 L12,31 L2,34 Z M13,14 L36,16 L45,20 L45,29 L38,29 L36,38 L30,38 L30,30 L13,30 Z M17,19 L17,25 L30,25 L30,20 Z"),
        ["Shotgun"] = (-18, "M2,14 L26,16 L26,20 L2,20 Z M2,22 L26,22 L26,27 L2,28 Z M28,14 L38,17 L48,24 L48,34 L42,34 L36,29 L34,36 L29,36 L28,28 Z M10,30 L22,29 L22,33 L10,34 Z"),
        ["Buckler"] = (0, "M24,6 A18,18 0 1 1 23.9,6 Z M24,11 A13,13 0 1 0 24.1,11 Z M24,17 A7,7 0 1 1 23.9,17 Z"),
        ["Shield"] = (0, "M24,3 L42,9 L42,24 C42,34 34,41 24,46 C14,41 6,34 6,24 L6,9 Z M24,9 L12,13 L12,24 C12,31 17,35.5 24,39.5 Z"),
        ["Tower Shield"] = (0, "M14,1 L34,1 L40,8 L40,40 L34,47 L14,47 L8,40 L8,8 Z M13,12 L13,20 L22,20 L22,8 L16,8 Z M35,12 L32,8 L26,8 L26,20 L35,20 Z M13,24 L13,37 L16,41 L22,41 L22,24 Z M26,24 L26,41 L32,41 L35,37 L35,24 Z"),
        ["Unit"] = (0, "M24,3 L42,13.5 L42,34.5 L24,45 L6,34.5 L6,13.5 Z M24,9 L11,16.5 L11,31.5 L24,39 L37,31.5 L37,16.5 Z M24,16 L31,20 L31,28 L24,32 L17,28 L17,20 Z"),
        ["Top"] = (0, "M16,5 C18,10 30,10 32,5 L46,13 L41,24 L36,21 L36,44 L12,44 L12,21 L7,24 L2,13 Z"),
        ["Bottom"] = (0, "M12,4 L36,4 L40,45 L28,45 L24,18 L20,45 L8,45 Z"),
        ["melee"] = (0, "M5,3 L12,4 L36,31 L40,27 L43,30 L38,35 L45,42 L42,45 L35,38 L30,43 L27,40 L31,36 L4,10 Z M43,3 L36,4 L28,13 L31,17 L44,10 Z M22,20 L12,31 L8,27 L5,30 L10,35 L3,42 L6,45 L13,38 L18,43 L21,40 L17,36 L26,25 Z"),
        ["gun"] = (0, "M24,7 A17,17 0 1 1 23.9,7 Z M24,12 A12,12 0 1 0 24.1,12 Z M22,2 L26,2 L26,17 L22,17 Z M22,31 L26,31 L26,46 L22,46 Z M2,22 L17,22 L17,26 L2,26 Z M31,22 L46,22 L46,26 L31,26 Z"),
        ["status"] = (0, "M24,2 C32,14 39,21 39,30 A15,15 0 0 1 9,30 C9,21 16,14 24,2 Z M16,29 C16,36 20,39 25,40 C21,37 20,33 20,29 Z"),
        ["tank"] = (0, "M24,3 L42,9 L42,24 C42,34 34,41 24,46 C14,41 6,34 6,24 L6,9 Z M21,14 L21,21 L14,21 L14,27 L21,27 L21,34 L27,34 L27,27 L34,27 L34,21 L27,21 L27,14 Z"),
        ["support"] = (0, "M24,43 C8,31 3,24 3,16 C3,9 8,5 13.5,5 C18,5 22,8 24,12 C26,8 30,5 34.5,5 C40,5 45,9 45,16 C45,24 40,31 24,43 Z"),
        ["loot"] = (0, "M12,6 L36,6 L46,18 L24,44 L2,18 Z M14,10 L8,17 L16,17 L20,10 Z M28,10 L32,17 L40,17 L34,10 Z M20,17 L28,17 L24,10 Z M9,20 L21,35 L16,20 Z M39,20 L32,20 L27,35 Z"),
        ["install"] = (0, "M5,17 L17,17 C12,6 32,6 27,17 L37,17 L37,26 C48,21 48,41 37,36 L37,45 L5,45 Z"),
        ["craft"] = (42, "M9,3 L34,3 L41,10 L41,17 L9,17 Z M21,19 L28,19 L28,50 L21,50 Z"),
        ["hunt"] = (0, "M24,7 A17,17 0 1 1 23.9,7 Z M24,12 A12,12 0 1 0 24.1,12 Z M22,2 L26,2 L26,17 L22,17 Z M22,31 L26,31 L26,46 L22,46 Z M2,22 L17,22 L17,26 L2,26 Z M31,22 L46,22 L46,26 L31,26 Z"),
        ["claw"] = (0, "M13,3 C18,14 18,30 7,45 C10,31 10,16 13,3 Z M25,1 C31,14 31,32 19,47 C22,32 22,15 25,1 Z M37,3 C44,14 43,30 32,45 C35,31 34,16 37,3 Z"),
        ["material"] = (0, "M24,3 L37,15 L32,45 L16,45 L11,15 Z M24,9 L17,16 L24,20 L31,16 Z M16,20 L19,40 L22.5,40 L22.5,23 Z"),
    };

    private static readonly Dictionary<string, Geometry> Cache = new();

    public static Path Make(string name, Brush fill, double size)
    {
        // A whole type is shown with one of its classes
        name = name switch { "Blade" => "Short Blade", "Gun" => "Assault", _ => name };
        if (!Shapes.ContainsKey(name)) name = "material";
        if (!Cache.TryGetValue(name, out var shape))
        {
            var (angle, path) = Shapes[name];
            shape = Geometry.Parse(path).Clone();
            shape.Transform = new RotateTransform(angle, 24, 24);
            shape.Freeze();
            Cache[name] = shape;
        }
        return new Path
        {
            Data = shape,
            Fill = fill,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
