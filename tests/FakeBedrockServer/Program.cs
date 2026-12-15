// Imitación mínima de bedrock_server para desarrollo y pruebas de integración.
// Escribe líneas con el mismo formato que BDS, abre el puerto TCP de server.properties (como NetherNet)
// y responde a algunos comandos por stdin.
//
// Comandos: stop, list, say <texto>, join <nombre> <xuid>, leave <nombre> <xuid>, crash, hang,
//           save hold | save query | save resume (la primera "save query" responde que aún no está listo),
//           kick "nombre" motivo, allowlist on|off|reload, permission reload, op|deop "nombre",
//           gamerule [regla valor], time set X, weather X.
// Con la lista de permitidos activa, "join" de alguien que no está en allowlist.json no deja rastro (como BDS).
// Variables: FAKE_BDS_CRASH_ON_START=1 (se cae nada más arrancar), FAKE_BDS_START_DELAY_MS.

using System.Globalization;
using System.Net;
using System.Net.Sockets;

const string Version = "1.26.0.2";
var players = new Dictionary<string, string>(StringComparer.Ordinal);
// Un mundo mínimo de bloques para fill, setblock, testforblock y structure save/load (con giro y espejo).
var blocks = new Dictionary<(int X, int Y, int Z), string>();
var structures = new Dictionary<string, (int SX, int SY, int SZ, Dictionary<(int X, int Y, int Z), string> Cells)>(StringComparer.Ordinal);

static void Log(string message, string level = "INFO") =>
    Console.WriteLine($"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss:fff", CultureInfo.InvariantCulture)} {level}] {message}");

var port = 19132;
var maxPlayers = 10;
var levelName = "Bedrock level";
string levelSeed = "";
var allowListOn = false;
var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["commandBlockOutput"] = "true", ["doDaylightCycle"] = "true", ["doEntityDrops"] = "true", ["doFireTick"] = "true",
    ["doInsomnia"] = "true", ["doImmediateRespawn"] = "false", ["doMobLoot"] = "true", ["doMobSpawning"] = "true",
    ["doTileDrops"] = "true", ["doWeatherCycle"] = "true", ["drowningDamage"] = "true", ["fallDamage"] = "true",
    ["fireDamage"] = "true", ["keepInventory"] = "false", ["mobGriefing"] = "true", ["naturalRegeneration"] = "true",
    ["pvp"] = "true", ["randomTickSpeed"] = "1", ["showCoordinates"] = "false", ["tntExplodes"] = "true",
};
bool InAllowList(string xuid) =>
    File.Exists("allowlist.json") && File.ReadAllText("allowlist.json").Contains($"\"{xuid}\"", StringComparison.Ordinal);
static string Unquote(string s) => s.Trim().Trim('"');
if (File.Exists("server.properties"))
{
    foreach (var raw in File.ReadAllLines("server.properties"))
    {
        var line = raw.Trim();
        if (line.StartsWith('#') || !line.Contains('='))
        {
            continue;
        }
        var key = line[..line.IndexOf('=')];
        var value = line[(line.IndexOf('=') + 1)..];
        switch (key)
        {
            case "server-port" when int.TryParse(value, out var p):
                port = p;
                break;
            case "max-players" when int.TryParse(value, out var m):
                maxPlayers = m;
                break;
            case "level-name":
                levelName = value;
                break;
            case "level-seed":
                levelSeed = value;
                break;
            case "allow-list":
                allowListOn = value == "true";
                break;
        }
    }
}

Console.WriteLine("NO LOG FILE! - setting up server logging...");
Log("Starting Server");
Log($"Version: {Version}");
Log("Session ID: 00000000-0000-0000-0000-000000000000");
Log($"Level Name: {levelName}");

if (Environment.GetEnvironmentVariable("FAKE_BDS_CRASH_ON_START") == "1")
{
    Log("Simulated crash during startup", "ERROR");
    return 3;
}

if (int.TryParse(Environment.GetEnvironmentVariable("FAKE_BDS_START_DELAY_MS"), out var delay))
{
    Thread.Sleep(delay);
}

var listener = new TcpListener(IPAddress.Any, port);
listener.Start();
_ = Task.Run(async () =>
{
    while (true)
    {
        try
        {
            using var c = await listener.AcceptTcpClientAsync();
        }
        catch
        {
            return;
        }
    }
});

// Crear el mundo si no existe, como hace BDS.
var worldDir = Path.Combine("worlds", levelName);
if (!Directory.Exists(worldDir))
{
    Directory.CreateDirectory(Path.Combine(worldDir, "db"));
    // Como BDS: la semilla de level-seed (un número tal cual; un texto, convertido en número) o una fija si está vacía.
    var seed = long.TryParse(levelSeed, out var n) ? n : levelSeed.Length > 0 ? levelSeed.GetHashCode(StringComparison.Ordinal) : -4172144997902289642L;
    File.WriteAllBytes(Path.Combine(worldDir, "level.dat"), LevelDatWithSeed(seed));
    File.WriteAllText(Path.Combine(worldDir, "levelname.txt"), levelName);
    File.WriteAllText(Path.Combine(worldDir, "db", "CURRENT"), "MANIFEST-000001\n");
    File.WriteAllText(Path.Combine(worldDir, "db", "000005.ldb"), new string('d', 4096));
}
var holding = false;
var queries = 0;

Log("Game mode: 0 Survival");
Log("Difficulty: 1 EASY");
Log($"IPv4 supported, port: {port}: Used for gameplay and LAN discovery");
Log("Server started.");

string? input;
while ((input = Console.ReadLine()) is not null)
{
    var parts = input.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length == 0)
    {
        continue;
    }
    switch (parts[0])
    {
        case "stop":
            Log("Server stop requested.");
            Log("Stopping server...");
            listener.Stop();
            Console.WriteLine("Quit correctly");
            return 0;
        case "list":
            Log($"There are {players.Count}/{maxPlayers} players online:");
            Console.WriteLine(string.Join(", ", players.Keys));
            break;
        case "say" when parts.Length > 1:
            Log($"[Server] {string.Join(' ', parts.Skip(1))}");
            break;
        case "join" when parts.Length == 3:
            if (allowListOn && !InAllowList(parts[2]))
            {
                break; // BDS rechaza en silencio: el cliente ve "No estás invitado".
            }
            players[parts[1]] = parts[2];
            Log($"Player connected: {parts[1]}, xuid: {parts[2]}");
            Log($"Player Spawned: {parts[1]} xuid: {parts[2]}, pfid: 0000000000000000");
            break;
        case "leave" when parts.Length == 3:
            players.Remove(parts[1]);
            Log($"Player disconnected: {parts[1]}, xuid: {parts[2]}, pfid: 0000000000000000");
            break;
        case "save" when parts.Length > 1 && parts[1] == "hold":
            if (holding)
            {
                Log("The command is already running", "ERROR");
            }
            else
            {
                holding = true;
                queries = 0;
                Log("Saving...");
            }
            break;
        case "save" when parts.Length > 1 && parts[1] == "query":
            if (!holding)
            {
                Log("A previous save has not been completed.");
                break;
            }
            if (queries++ == 0)
            {
                Log("A previous save has not been completed.");
                break;
            }
            Log("Data saved. Files are now ready to be copied.");
            // Se simula que BDS sigue escribiendo: el archivo crece, pero hay que copiar solo la longitud indicada.
            var listed = Directory.EnumerateFiles(worldDir, "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith("levelname.txt", StringComparison.Ordinal))
                .Select(f => $"{Path.GetRelativePath("worlds", f).Replace('\\', '/')}:{new FileInfo(f).Length}")
                .ToList();
            foreach (var f in Directory.EnumerateFiles(Path.Combine(worldDir, "db")))
            {
                File.AppendAllText(f, "BASURA-POSTERIOR");
            }
            Console.WriteLine(string.Join(", ", listed));
            break;
        case "save" when parts.Length > 1 && parts[1] == "resume":
            holding = false;
            Log("Changes to the level are resumed.");
            break;
        case "kick" when parts.Length > 1:
        {
            // kick "Nombre con espacios" motivo
            var rest = input.Trim()[5..].Trim();
            string target, reason;
            if (rest.StartsWith('"'))
            {
                var close = rest.IndexOf('"', 1);
                target = rest[1..close];
                reason = rest[(close + 1)..].Trim();
            }
            else
            {
                var sp = rest.IndexOf(' ');
                target = sp < 0 ? rest : rest[..sp];
                reason = sp < 0 ? "" : rest[(sp + 1)..];
            }
            if (players.Remove(target, out var kx))
            {
                Log($"Kicked {target} from the game: '{reason}'");
                Log($"Player disconnected: {target}, xuid: {kx}, pfid: 0000000000000000");
            }
            else
            {
                Log("No targets matched selector", "ERROR");
            }
            break;
        }
        case "allowlist" when parts.Length > 1:
            switch (parts[1])
            {
                case "on": allowListOn = true; Log("Allowlist is now on"); break;
                case "off": allowListOn = false; Log("Allowlist is now off"); break;
                case "reload": Log("Allowlist reloaded from file."); break;
                default: Log("Unknown allowlist command", "ERROR"); break;
            }
            break;
        case "tell" when parts.Length > 1:
            Log($"[Server -> {Unquote(input.Trim()[5..].Split('"', StringSplitOptions.RemoveEmptyEntries)[0])}] (privado)");
            break;
        case "permission" when parts.Length > 1 && parts[1] == "reload":
            Log("Permissions reloaded from file.");
            break;
        case "op" or "deop" when parts.Length > 1:
            Log(parts[0] == "op" ? $"Opped: {Unquote(input.Trim()[3..])}" : $"De-opped: {Unquote(input.Trim()[5..])}");
            break;
        case "gamerule" when parts.Length == 1:
            Log(string.Join(", ", rules.Select(kv => $"{kv.Key.ToLowerInvariant()} = {kv.Value}")));
            break;
        case "gamerule" when parts.Length == 3:
        {
            var kv = parts[2].Split(' ', 2);
            rules[parts[1]] = parts[2].Trim();
            Log($"Game rule {parts[1]} has been updated to {parts[2].Trim()}");
            _ = kv;
            break;
        }
        case "time" when parts.Length == 3 && parts[1] == "set":
            Log($"Set the time to {parts[2]}");
            break;
        case "weather" when parts.Length > 1:
            Log($"Changing to {parts[1]} weather");
            break;
        case "querytarget":
        {
            // querytarget @a[name="X"]: como BDS, la altura va a los ojos (1,62 por encima de los pies).
            var m = System.Text.RegularExpressions.Regex.Match(input, "name=\"([^\"]+)\"");
            if (m.Success && players.ContainsKey(m.Groups[1].Value))
            {
                // Cada jugador 8 bloques más allá que el anterior (el primero, en x=10,5).
                var index = players.Keys.ToList().IndexOf(m.Groups[1].Value);
                var x = (10.5 + index * 8).ToString(CultureInfo.InvariantCulture);
                Log($"Target data: [{{\"dimension\":0,\"position\":{{\"x\":{x},\"y\":65.62,\"z\":-3.3}},\"uniqueId\":\"-12884901887\",\"yRot\":-90.0}}]");
            }
            else
            {
                Log("No targets matched selector");
            }
            break;
        }
        case "execute" when input.Contains(" run tp @a ", StringComparison.Ordinal):
            Log(players.Count == 0 ? "No targets matched selector" : $"Teleported {string.Join(", ", players.Keys)}");
            break;
        case "tp" or "execute" when input.Contains("tp @a[", StringComparison.Ordinal) || input.Contains(" run spreadplayers ", StringComparison.Ordinal):
        {
            var names = System.Text.RegularExpressions.Regex.Matches(input, "name=\"([^\"]+)\"").Select(x => x.Groups[1].Value).ToList();
            if (names.Count == 0 || names.Any(n => !players.ContainsKey(n)))
            {
                Log("No targets matched selector");
            }
            else if (input.Contains(" spreadplayers ", StringComparison.Ordinal))
            {
                Log("Successfully spread 1 players");
            }
            else if (input.EndsWith(" 0 0 0 true", StringComparison.Ordinal))
            {
                Log("Unable to teleport: there are blocks in the way");
            }
            else
            {
                Log($"Teleported {names[0]}");
            }
            break;
        }
        case "execute" when input.Contains(" run fill ", StringComparison.Ordinal):
        {
            var a = input[(input.IndexOf(" run fill ", StringComparison.Ordinal) + 10)..].Split(' ');
            var n = a.Take(6).Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            var count = 0;
            for (var x = Math.Min(n[0], n[3]); x <= Math.Max(n[0], n[3]); x++)
            {
                for (var y = Math.Min(n[1], n[4]); y <= Math.Max(n[1], n[4]); y++)
                {
                    for (var z = Math.Min(n[2], n[5]); z <= Math.Max(n[2], n[5]); z++)
                    {
                        if (a[6] == "air") { blocks.Remove((x, y, z)); } else { blocks[(x, y, z)] = a[6]; }
                        count++;
                    }
                }
            }
            Log($"{count} blocks filled");
            break;
        }
        case "execute" when input.Contains(" run setblock ", StringComparison.Ordinal):
        {
            var a = input[(input.IndexOf(" run setblock ", StringComparison.Ordinal) + 14)..].Split(' ');
            blocks[(int.Parse(a[0], CultureInfo.InvariantCulture), int.Parse(a[1], CultureInfo.InvariantCulture), int.Parse(a[2], CultureInfo.InvariantCulture))] = a[3];
            Log("Block placed");
            break;
        }
        case "execute" when input.Contains(" run testforblock ", StringComparison.Ordinal):
        {
            var a = input[(input.IndexOf(" run testforblock ", StringComparison.Ordinal) + 18)..].Split(' ');
            var key = (int.Parse(a[0], CultureInfo.InvariantCulture), int.Parse(a[1], CultureInfo.InvariantCulture), int.Parse(a[2], CultureInfo.InvariantCulture));
            var here = blocks.GetValueOrDefault(key, "air");
            Log(here == a[3] ? $"Successfully found the block at {a[0]},{a[1]},{a[2]}." : $"The block at {a[0]},{a[1]},{a[2]} is {here} (expected: {a[3]}).");
            break;
        }
        case "structure" when parts.Length > 2 && parts[1] == "delete":
            structures.Remove(parts[2]);
            Log($"Deleted structure {parts[2]}");
            break;
        case "execute" when input.Contains(" run structure ", StringComparison.Ordinal):
        {
            var cmd = input[(input.IndexOf(" run structure ", StringComparison.Ordinal) + 15)..].Split(' ');
            int N(int i) => int.Parse(cmd[i], CultureInfo.InvariantCulture);
            if (cmd.Length >= 2 && cmd[1].Contains("noexiste", StringComparison.Ordinal))
            {
                Log($"Unable to find structure {cmd[1]}");
            }
            else if (cmd[0] == "save")
            {
                if (cmd.Length >= 8)
                {
                    var (x0, y0, z0) = (Math.Min(N(2), N(5)), Math.Min(N(3), N(6)), Math.Min(N(4), N(7)));
                    var (sx, sy, sz) = (Math.Abs(N(5) - N(2)) + 1, Math.Abs(N(6) - N(3)) + 1, Math.Abs(N(7) - N(4)) + 1);
                    var cells = new Dictionary<(int X, int Y, int Z), string>();
                    for (var x = 0; x < sx; x++) { for (var y = 0; y < sy; y++) { for (var z = 0; z < sz; z++)
                    {
                        if (blocks.TryGetValue((x0 + x, y0 + y, z0 + z), out var b)) { cells[(x, y, z)] = b; }
                    } } }
                    structures[cmd[1]] = (sx, sy, sz, cells);
                }
                Log($"Saved structure {cmd[1]}");
            }
            else
            {
                if (cmd.Length >= 5 && structures.TryGetValue(cmd[1], out var st))
                {
                    var rotation = cmd.Length > 5 ? int.Parse(cmd[5].Replace("_degrees", "", StringComparison.Ordinal), CultureInfo.InvariantCulture) : 0;
                    var mirror = cmd.Length > 6 ? cmd[6] : "none";
                    var (ox, oy, oz) = (N(2), N(3), N(4));
                    var (nsx, nsz) = rotation is 90 or 270 ? (st.SZ, st.SX) : (st.SX, st.SZ);
                    for (var x = 0; x < nsx; x++) { for (var y = 0; y < st.SY; y++) { for (var z = 0; z < nsz; z++) { blocks.Remove((ox + x, oy + y, oz + z)); } } }
                    foreach (var ((x, y, z), b) in st.Cells)
                    {
                        // Como lo entiende CubeKeeper: espejo antes que giro, giro horario visto desde arriba.
                        var mx = mirror is "x" or "xz" ? st.SX - 1 - x : x;
                        var mz = mirror is "z" or "xz" ? st.SZ - 1 - z : z;
                        var (nx, nz) = rotation switch
                        {
                            90 => (st.SZ - 1 - mz, mx),
                            180 => (st.SX - 1 - mx, st.SZ - 1 - mz),
                            270 => (mz, st.SX - 1 - mx),
                            _ => (mx, mz),
                        };
                        blocks[(ox + nx, oy + y, oz + nz)] = b;
                    }
                }
                Log($"Loaded structure {cmd[1]}");
            }
            break;
        }
        case "give":
        {
            var m = System.Text.RegularExpressions.Regex.Match(input, "name=\"([^\"]+)\"\\] (\\S+)");
            if (m.Success && players.ContainsKey(m.Groups[1].Value))
            {
                Log($"Gave {m.Groups[2].Value} * 1 to {m.Groups[1].Value}");
            }
            else
            {
                Log("No targets matched selector");
            }
            break;
        }
        case "crash":
            Log("Simulated crash", "ERROR");
            return 139;
        case "hang":
            // Deja de leer stdin: sirve para probar la parada forzada.
            Thread.Sleep(Timeout.Infinite);
            break;
        default:
            Log($"Unknown command: {parts[0]}. Please check that the command exists and that you have permission to use it.", "ERROR");
            break;
    }
}

return 0;

// level.dat de verdad en lo mínimo: cabecera de 8 bytes y un compuesto NBT little-endian con RandomSeed.
static byte[] LevelDatWithSeed(long seed)
{
    using var nbt = new MemoryStream();
    using (var w = new BinaryWriter(nbt, System.Text.Encoding.UTF8, leaveOpen: true))
    {
        w.Write((byte)10);
        w.Write((short)0);
        w.Write((byte)4);
        var name = System.Text.Encoding.UTF8.GetBytes("RandomSeed");
        w.Write((short)name.Length);
        w.Write(name);
        w.Write(seed);
        w.Write((byte)0);
    }
    using var file = new MemoryStream();
    using (var w = new BinaryWriter(file))
    {
        w.Write(10); // versión del formato
        w.Write((int)nbt.Length);
        w.Write(nbt.ToArray());
    }
    return file.ToArray();
}
