// 反编译源码里同时引到了 Java.Lang 和 System,Math/Path/Color 这些名字会打架。
// 统一在这里定别名,省得逐个文件改。
global using Math = System.Math;
global using Path = System.IO.Path;
global using File = System.IO.File;
global using Directory = System.IO.Directory;
global using Stream = System.IO.Stream;
global using Exception = System.Exception;
global using Random = System.Random;
global using Timer = System.Threading.Timer;
global using Thread = System.Threading.Thread;
global using Task = System.Threading.Tasks.Task;
global using Environment = System.Environment;
global using Console = System.Console;
global using Uri = System.Uri;
global using Version = System.Version;
global using Attribute = System.Attribute;
global using Enum = System.Enum;
global using Array = System.Array;
global using Convert = System.Convert;
global using TimeSpan = System.TimeSpan;
global using DateTime = System.DateTime;
global using Debug = System.Diagnostics.Debug;
global using Stopwatch = System.Diagnostics.Stopwatch;