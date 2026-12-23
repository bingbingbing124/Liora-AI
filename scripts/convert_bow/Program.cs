using System.IO;
using System.Text.Json;
using DesktopPet.Core;

const string source = "tests/gesture_fixture/Courtesy.bvh";
if (new FileInfo(source).Length > 65536) throw new InvalidDataException("BVH size");
var clip = BowMotion.ConvertBvh(File.ReadAllText(source));
Directory.CreateDirectory("config/gestures");
File.WriteAllText("config/gestures/bow.json", JsonSerializer.Serialize(clip) + "\n");
