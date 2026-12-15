using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;

namespace SignBridge.Api.Atendimento;

public sealed record Outcome(bool Resolved, bool Expired, long Seconds, int Reconnects, int Errors);
public sealed record Totals(int Closed = 0, int Resolved = 0, int Expired = 0, long Seconds = 0,
    int Reconnects = 0, int Errors = 0)
{
    public Totals Include(Outcome value) => new(Closed + 1, Resolved + (value.Resolved ? 1 : 0),
        Expired + (value.Expired ? 1 : 0), Seconds + value.Seconds, Reconnects + value.Reconnects, Errors + value.Errors);
}

public sealed record UnitSettings(string Name, string Owner, string Zone, TimeOnly Opens, TimeOnly Closes,
    int Days, bool Paused, bool Expanded, bool Simulation, bool Camera);

public sealed record AdminCommand(string Action, string? Organization = null, string? Unit = null,
    string? Name = null, UnitSettings? Settings = null, string? Operator = null);

public sealed record OrganizationInfo(string Id, string Name);
public sealed record OperatorInfo(string Id, string Name);
public sealed record UnitInfo(string Id, string Organization, UnitSettings Settings, Totals Totals,
    OperatorInfo[] Operators, string Status, bool Reviewed, bool CameraReady);
public sealed record Dashboard(bool Root, OrganizationInfo[] Organizations, UnitInfo[] Units, string? IssuedKey);
public sealed record PublicUnit(string Id, string Name, string Organization, string Zone, TimeOnly Opens,
    TimeOnly Closes, int Days, string Status, bool Expanded, bool Simulation, bool Camera, string Version,
    IEnumerable<CatalogPair> Items, MediaPack? Media);

public sealed class UnitDirectory
{
    private sealed record Organization(string Id, string Name, string Hash);
    private sealed record Staff(string Id, string Name, string Hash);
    private sealed record Unit(string Id, string Organization, UnitSettings Settings, List<Staff> Staff, Totals Totals);
    private sealed record Registry(List<Organization> Organizations, List<Unit> Units);
    private readonly Lock gate = new();
    private readonly TimeProvider clock;
    private readonly string? adminHash;
    private readonly string? path;
    private readonly string? mediaRoot;
    private readonly bool allowCamera;
    private readonly Dictionary<string, Sessions> desks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MediaPack?> packs = new(StringComparer.Ordinal);
    private Registry registry;
    private bool dirty;
    private readonly string demoHash;

    public UnitDirectory(TimeProvider clock, string demoKey, string? adminKey, string? path,
        string? mediaRoot, bool allowCamera)
    {
        this.clock = clock;
        demoHash = Hash(demoKey);
        adminHash = adminKey is { Length: >= 24 and <= 128 } && adminKey != demoKey ? Hash(adminKey) : null;
        this.path = path;
        this.mediaRoot = mediaRoot;
        this.allowCamera = allowCamera;
        registry = path != null && File.Exists(path)
            ? JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(path)) ?? throw new InvalidDataException()
            : new Registry([new("demo", "SignBridge", "")],
                [new("demo", "demo", new("Recepção fictícia", "Equipe de demonstração", "America/Sao_Paulo",
                    default, default, 127, false, true, true, allowCamera), [], new())]);
        foreach (Unit unit in registry.Units)
        {
            Initialize(unit);
        }
    }

    private static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    private static bool Matches(string hash, string raw) => CryptographicOperations.FixedTimeEquals(
        Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(Hash(raw)));
    private static string Issue() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    private static string Id() => Guid.NewGuid().ToString("N");
    private static string Name(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 80
        ? name.Trim() : throw new ArgumentException("Informe um nome de até 80 caracteres.");

    private void Initialize(Unit unit)
    {
        UnitSettings config = unit.Settings;
        packs[unit.Id] = config.Simulation ? null :
            MediaPack.Load(mediaRoot, unit.Id, config.Expanded, config.Camera && allowCamera);
        desks[unit.Id] = new Sessions(clock, "", config.Expanded,
            key => (unit.Id == "demo" && Matches(demoHash, key)) ||
                unit.Staff.Any(s => Matches(s.Hash, key)),
            outcome =>
            {
                int index = registry.Units.FindIndex(u => u.Id == unit.Id);
                Unit current = registry.Units[index];
                registry.Units[index] = current with { Totals = current.Totals.Include(outcome) };
                dirty = true;
            });
    }

    private string Status(Unit unit)
    {
        UnitSettings s = unit.Settings;
        if (s.Paused)
        {
            return "paused";
        }

        if (!s.Simulation && packs[unit.Id] == null)
        {
            return "pending";
        }

        if (unit.Id != "demo" && unit.Staff.Count == 0)
        {
            return "unstaffed";
        }

        DateTimeOffset local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(s.Zone));
        TimeOnly time = TimeOnly.FromDateTime(local.DateTime);
        if (s.Opens != s.Closes && !time.IsBetween(s.Opens, s.Closes))
        {
            return "closed";
        }

        DayOfWeek day = s.Closes < s.Opens && time < s.Closes ? local.AddDays(-1).DayOfWeek : local.DayOfWeek;
        return (s.Days & (1 << (int)day)) != 0 ? "open" : "closed";
    }

    private bool Camera(Unit u) => allowCamera && u.Settings.Camera &&
        (u.Settings.Simulation || packs[u.Id]?.Model != null);

    public PublicUnit? Describe(string id)
    {
        lock (gate)
        {
            Unit? unit = registry.Units.Find(u => u.Id == id);
            if (unit == null)
            {
                return null;
            }

            UnitSettings s = unit.Settings;
            string status = Status(unit);
            MediaPack? media = packs[id];
            if (status != "open" && media != null)
            {
                media = new MediaPack(new(StringComparer.Ordinal) { ["fechada"] = media.Clips["fechada"] }, null);
            }

            return new(id, s.Name, registry.Organizations.Single(o => o.Id == unit.Organization).Name,
                s.Zone, s.Opens, s.Closes, s.Days, status, s.Expanded, s.Simulation, Camera(unit),
                Catalog.Version, Catalog.Items.Take(s.Expanded ? Catalog.Items.Count : 1), media);
        }
    }

    public T Use<T>(string id, Func<Sessions, T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (gate)
        {
            Unit? unit = registry.Units.Find(u => u.Id == id);
            if (unit == null || Status(unit) != "open")
            {
                throw new HubException("Acesso inválido ou expirado.");
            }

            return action(desks[id]);
        }
    }

    public void Disconnect(string id, string connection)
    {
        lock (gate)
        {
            desks.GetValueOrDefault(id)?.Disconnect(connection);
        }
    }

    public void Sweep()
    {
        lock (gate)
        {
            for (int i = 0; i < registry.Units.Count; i++)
            {
                Unit unit = registry.Units[i];
                Sessions desk = desks[unit.Id];
                if (Status(unit) != "open")
                {
                    desk.Suspend();
                }

                desk.Sweep();
            }

            if (dirty)
            {
                Save(registry);
            }
        }
    }

    private void Save(Registry next)
    {
        if (path != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(next));
            File.Move(temp, path, true);
        }

        dirty = false;
    }

    public Dashboard Manage(string key, AdminCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        lock (gate)
        {
            if (adminHash == null || string.IsNullOrWhiteSpace(key) || key.Length > 128)
            {
                throw new UnauthorizedAccessException();
            }

            bool root = Matches(adminHash, key);
            string? scope = root ? null : registry.Organizations.Find(o => Matches(o.Hash, key))?.Id;
            if (!root && scope == null)
            {
                throw new UnauthorizedAccessException();
            }

            bool Owns(string id) => root || scope == id;
            string? issued = null;
            Registry next = new([.. registry.Organizations], [.. registry.Units]);
            Unit? changed = null;
            switch (command.Action)
            {
                case "list":
                    break;
                case "createOrg" when root:
                    issued = Issue();
                    next.Organizations.Add(new(Id(), Name(command.Name), Hash(issued)));
                    break;
                case "rotateOrg" when root:
                    int org = next.Organizations.FindIndex(o => o.Id == command.Organization && o.Id != "demo");
                    if (org < 0)
                    {
                        throw new ArgumentException("Organização inválida.");
                    }

                    issued = Issue();
                    next.Organizations[org] = next.Organizations[org] with { Hash = Hash(issued) };
                    break;
                case "createUnit":
                    if (command.Organization == null || !Owns(command.Organization) ||
                        !next.Organizations.Exists(o => o.Id == command.Organization))
                    {
                        throw new UnauthorizedAccessException();
                    }

                    changed = new(Id(), command.Organization, Validate(command.Settings), [], new());
                    next.Units.Add(changed);
                    break;
                case "update":
                case "addStaff":
                case "removeStaff":
                case "reload":
                    int index = next.Units.FindIndex(u => u.Id == command.Unit && Owns(u.Organization));
                    if (index < 0)
                    {
                        throw new UnauthorizedAccessException();
                    }

                    Unit unit = next.Units[index];
                    List<Staff> staff = [.. unit.Staff];
                    UnitSettings settings = unit.Settings;
                    if (command.Action == "update")
                    {
                        settings = Validate(command.Settings);
                        if ((unit.Id == "demo" && !settings.Simulation) || (!unit.Settings.Simulation && settings.Simulation))
                        {
                            throw new ArgumentException("Use uma unidade separada para testes.");
                        }
                    }
                    else if (command.Action == "addStaff")
                    {
                        issued = Issue();
                        staff.Add(new(Id(), Name(command.Name), Hash(issued)));
                    }
                    else if (command.Action == "removeStaff" && staff.RemoveAll(s => s.Id == command.Operator) == 0)
                    {
                        throw new ArgumentException("Atendente inválido.");
                    }

                    desks[unit.Id].Suspend();
                    changed = registry.Units[index] with { Settings = settings, Staff = staff };
                    next.Units[index] = changed;
                    break;
                default:
                    throw new UnauthorizedAccessException();
            }

            if (command.Action != "list")
            {
                Save(next);
                registry = next;
                if (changed != null)
                {
                    Initialize(changed);
                }
            }

            return new(root, registry.Organizations.Where(o => Owns(o.Id)).Select(o => new OrganizationInfo(o.Id, o.Name)).ToArray(),
                registry.Units.Where(u => Owns(u.Organization)).Select(u => new UnitInfo(u.Id, u.Organization,
                    u.Settings, u.Totals, u.Staff.Select(s => new OperatorInfo(s.Id, s.Name)).ToArray(),
                    Status(u), packs[u.Id] != null, Camera(u))).ToArray(), issued);
        }
    }

    private static UnitSettings Validate(UnitSettings? settings)
    {
        if (settings == null || settings.Days is < 1 or > 127 || string.IsNullOrWhiteSpace(settings.Zone) ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(settings.Zone, out _))
        {
            throw new ArgumentException("Confira os dias da semana e o fuso horário.");
        }

        return settings with { Name = Name(settings.Name), Owner = Name(settings.Owner) };
    }
}
