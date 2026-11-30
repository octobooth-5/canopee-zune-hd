using System.Diagnostics;
using Dorado.Platform;
using Dorado.Platform.Desktop.Software;
using GitHubZune;

if (args.Length is < 2 or > 4)
    throw new ArgumentException("Usage: CanopeeLive <content-parent> <captures|--interactive> [bridge-port] [viewer-port|--check-retry]");

const int width = 272, height = 480;
const uint rule = 0xFF2C282F;
const int ListTopRow = 176;
int port = args.Length >= 3 ? int.Parse(args[2]) : 8765;
var graphics = new SoftwareGraphicsBackend(width, height);
PlatformHost.Graphics = graphics;
PlatformHost.AppDirectory = Path.GetFullPath(args[0]);
using var client = new LiveFeedClient(port);
using var app = new Game1(client);

if (args[1] == "--interactive")
{
    await InteractivePreview.Run(app, graphics, client, args.Length == 4 ? int.Parse(args[3]) : 8766);
    return;
}

bool checkRetry = args.Length == 4 && args[3] == "--check-retry";
if (args.Length == 4 && !checkRetry) throw new ArgumentException($"Option inconnue : {args[3]}");
string captures = Path.GetFullPath(args[1]);
Directory.CreateDirectory(captures);

uint[] Tick(int x = 0, int y = 0, int frames = 1)
{
    PlatformHost.Input = x == 0 ? ScriptedInputSource.Empty :
        new ScriptedInputSource(_ => new InputSnapshot
        {
            Touches = new[] { new TouchPoint(1, x, y, TouchState.Pressed, 1) },
        });
    app.Tick();
    PlatformHost.Input = ScriptedInputSource.Empty;
    // A tap fires when the finger lifts, so count frames from the release.
    for (int i = x == 0 ? 1 : 0; i < frames; i++) app.Tick();
    return graphics.SnapshotBackbuffer();
}

uint[] Drag(int x, int fromY, int toY, int steps, int settle)
{
    TouchPoint At(int i, TouchState state) => new(1, x, fromY + (toY - fromY) * i / steps, state, 1);
    for (int i = 0; i <= steps + 1; i++)
    {
        TouchPoint touch = i == 0 ? At(0, TouchState.Pressed) : i > steps ? At(steps, TouchState.Released) : At(i, TouchState.Moved);
        PlatformHost.Input = new ScriptedInputSource(_ => new InputSnapshot { Touches = new[] { touch } });
        app.Tick();
    }
    PlatformHost.Input = ScriptedInputSource.Empty;
    return Tick(frames: settle);
}

uint[] Refresh()
{
    Tick(221, 72);
    Require(client.IsRefreshing, "Le bouton lance bien une requete");
    var timer = Stopwatch.StartNew();
    while (client.IsRefreshing && timer.Elapsed < TimeSpan.FromSeconds(30))
    {
        Thread.Sleep(16);
        Tick();
    }
    Require(!client.IsRefreshing, "La requete se termine sans bloquer le rendu");
    return graphics.SnapshotBackbuffer();
}

int Rows(uint[] frame) =>
    Enumerable.Range(0, 6).Count(i => frame[(226 + 48 * i) * width + 16] == rule);

bool Rule(uint[] frame, int y) => frame[y * width + 16] == rule && frame[y * width + 255] == rule;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    Console.WriteLine("OK " + message);
}

Require(Rows(Tick()) == 0, "Aucun instantane embarque n'est utilise en mode direct");
graphics.SavePng(Path.Combine(captures, "canopee-avant.png"));
uint[] issues = Refresh();
Require(Rows(issues) > 0, "Dorado affiche les issues recues via HTTP");
graphics.SavePng(Path.Combine(captures, "canopee-direct.png"));

uint[] pulls = Tick(176, 112, 16);
Require(Rows(pulls) > 0 && !pulls.SequenceEqual(issues), "L'onglet PR lit le meme flux");
uint[] detail = Tick(82, 195, 16);
Require(detail[132 * width + 16] == rule && Rows(detail) < Rows(pulls),
    "Un tap ouvre le detail d'une PR recue");
graphics.SavePng(Path.Combine(captures, "canopee-pr-direct.png"));

if (checkRetry)
{
    Tick(50, 106, 16);
    issues = Tick(50, 106, 16);
    Require(Rows(issues) == 6 && !Rule(issues, 470), "L'onglet issues commence en haut de la liste");
    // Nine rows of 48 px overflow the 304 px list by 140 px: pull past the end and let it spring back.
    uint[] stretched = Drag(120, 440, 200, 12, 1);
    Require(!Rule(stretched, 470) && !Rule(stretched, 226), "Le glisser suit le doigt au-dela de la fin");
    issues = Drag(120, 440, 200, 12, 90);
    Require(Rule(issues, 470) && !Rule(issues, 226), "La liste revient en butee apres le debordement");
    uint[] tapped = Tick(120, 450, 16);
    Require(tapped[132 * width + 16] == rule, "Un tap apres defilement ouvre la ligne visible");
    issues = Tick(30, 112, 30);
    Require(Rule(issues, 470), "La fleche de retour revient a la liste sans perdre la position");
    uint[] failed = Refresh();
    Require(issues.AsSpan(ListTopRow * width).SequenceEqual(failed.AsSpan(ListTopRow * width)) &&
            !issues.AsSpan(66 * width, 26 * width).SequenceEqual(failed.AsSpan(66 * width, 26 * width)),
        "Un echec affiche un etat distinct et conserve les donnees et le defilement");
    Refresh();
    uint[] recovered = Tick(frames: 90);
    int recoveredRows = Rows(recovered);
    Require(recoveredRows == 2,
        $"Une nouvelle reponse remplace les donnees et ramene le defilement en haut ({recoveredRows} lignes)");
    uint[] top = Drag(120, 300, 200, 8, 1);
    Require(Rows(top) == 0, "Une liste courte suit aussi le doigt");
    Require(Rows(Tick(frames: 60)) == 2, "Puis revient elastiquement");
}
