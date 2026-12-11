using System;
using System.Collections.Generic;
using System.Text;
using Skyrunner.Sim.Empire;
using Skyrunner.Talk;
using UnityEngine;

namespace Skyrunner.Client
{
    /// <summary>
    /// The whole interface, in IMGUI: the top bar (date, money, heat, speed), the objective and the party, the place the
    /// party stands at and what can be done there, the encounter window, the panels (crew, empire, lieutenants, log,
    /// console, saves) and the map's labels and clicks. Left click selects a place or party; right click travels there.
    /// Every action goes through the same commands as the console client.
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        public GameRunner? runner;
        public MapView? mapView;
        public RtsCamera? cam;
        /// <summary>The compiled talk story (skyrunner.json, written by SceneBuilder from skyrunner.ink).</summary>
        public TextAsset? talkStory;
        private Scene? _talk;
        private Game? _phaseGame;
        private Phase _phaseSeen;
        private int _endingsSeen;
        private readonly HashSet<string> _captivesSeen = new HashSet<string>();

        /// <summary>A group of prisoners, ours or taken by us, that was not there last frame.</summary>
        private Captive? NewCaptive(Game g) =>
            g.Captives.Find(c => (c.HeldBy == Orgs.Player || c.From == Orgs.Player) && !_captivesSeen.Contains(c.Id));
        private Vector2 _talkScroll;

        private enum Panel { None, Crew, Empire, Market, Orders, Supply, Log, Console, Menu, Help }

        private Panel _panel = Panel.None;
        private string _toast = "";
        private float _toastUntil;
        private string _amount = "100";
        private string _cash = "1000";
        private string _men = "3";
        private string _console = "";
        private string _consoleOut = "Type help for the commands.";
        private Vector2 _consoleScroll, _logScroll, _panelScroll, _placeScroll;
        private string _saveName = "slot1";
        private string _seed = "1";
        private string _selectedSite = "";
        private string _selectedParty = "";
        private string _orderParty = "";
        private string _supplyFrom = "";
        private string _supplyTo = "";
        private string _supplyGood = "grass";
        private long _seenEvents;
        private readonly List<string> _feed = new List<string>();
        private GUIStyle? _small, _title, _box;
        private bool _focusedOnce;

        private Game? G => runner != null ? runner.Game : null;
        private Shell? Sh => runner != null ? runner.Shell : null;

        private void Start()
        {
            if (runner == null) runner = FindAnyObjectByType<GameRunner>();
            if (mapView == null) mapView = FindAnyObjectByType<MapView>();
            if (cam == null) cam = FindAnyObjectByType<RtsCamera>();
            if (runner != null)
                runner.GameChanged += () =>
                {
                    _seenEvents = 0;
                    _feed.Clear();
                    _focusedOnce = false;
                };
        }

        private void Toast(string s)
        {
            _toast = s;
            _toastUntil = Time.unscaledTime + 6f;
        }

        /// <summary>Runs a shell command and shows its first line.</summary>
        private void Act(string cmd)
        {
            if (Sh == null)
                return;
            string r = Sh.Do(cmd);
            int nl = r.IndexOf('\n');
            Toast(nl >= 0 ? r.Substring(0, nl) : r);
        }

        private void Update()
        {
            Game? g = G;
            if (g == null)
                return;
            int from = g.EventIndexAfter(_seenEvents);
            _seenEvents = g.EventsLogged;
            for (int i = from; i < g.Events.Count; i++)
            {
                GameEvent e = g.Events[i];
                if (e.Player)
                    _feed.Add(e.Text);
            }
            if (_feed.Count > 200)
                _feed.RemoveRange(0, _feed.Count - 200);
            if (!_focusedOnce && mapView != null && cam != null && g.Main != null)
            {
                cam.focus = MapView.ToWorld(g.Main.X, g.Main.Y);
                _focusedOnce = true;
            }
        }

        // ---------------------------------------------------------------- drawing

        private void Styles()
        {
            if (_small != null)
                return;
            _small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true, richText = true };
            _title = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            _box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 12, wordWrap = true, padding = new RectOffset(8, 8, 6, 6) };
        }

        private void OnGUI()
        {
            Styles();
            if (runner == null)
                return;
            if (runner.LoadError.Length > 0)
            {
                GUI.Box(new Rect(20, 20, 640, 90), runner.LoadError, _box);
                return;
            }
            Game? g = G;
            if (g == null)
                return;
            // The night Rafa dies and an ending open their own scenes, when they happen in the game on screen.
            if (g == _phaseGame && _phaseSeen == Phase.Prologue && g.Phase == Phase.Boss)
                Talk("takeover");
            else if (g == _phaseGame && g.Endings.Count > _endingsSeen)
                Talk("ending");
            else if (g == _phaseGame && NewCaptive(g) is Captive fresh)
                Talk("captives", fresh.Id);
            _phaseGame = g;
            _phaseSeen = g.Phase;
            _endingsSeen = g.Endings.Count;
            _captivesSeen.Clear();
            foreach (Captive c in g.Captives)
                _captivesSeen.Add(c.Id);
            DrawLabels(g);
            HandleMapClicks(g);
            TopBar(g);
            LeftColumn(g);
            Feed();
            if (_panel != Panel.None)
                GUILayout.Window(1, new Rect(Screen.width - 520, 44, 500, Screen.height - 150), PanelWindow, _panel.ToString());
            if (_selectedSite.Length > 0 || _selectedParty.Length > 0)
                GUILayout.Window(2, new Rect(Screen.width / 2 - 170, Screen.height - 210, 340, 160), SelectionWindow, "Selected");
            if (_talk != null)
                GUILayout.Window(4, new Rect(Screen.width / 2 - 260, Screen.height / 2 - 170, 520, 340), TalkWindow, "Talk");
            if (g.Pending != null)
                GUILayout.Window(3, new Rect(Screen.width / 2 - 230, Screen.height / 2 - 110, 460, 220), EncounterWindow, "Encounter");
            if (g.OrgFallen)
                GUI.Box(new Rect(Screen.width / 2 - 220, 80, 440, 60), "Your organisation is finished. Load a save, or start a new game (Menu).", _box);
            if (_toast.Length > 0 && Time.unscaledTime < _toastUntil)
                GUI.Box(new Rect(Screen.width / 2 - 260, 44, 520, 26), _toast, _box);
        }

        private void TopBar(Game g)
        {
            GUILayout.BeginArea(new Rect(0, 0, Screen.width, 40), GUI.skin.box);
            GUILayout.BeginHorizontal();
            OrgState o = g.PlayerOrg;
            GUILayout.Label("<b>" + g.Clock() + "</b>   Bank " + Game.Money(g.Ledger.Balance(Ledger.Clean(Orgs.Player))) +
                            "   Safe " + Game.Money(g.Ledger.Balance(Ledger.Dirty(Orgs.Player))) +
                            "   Heat " + Mathf.RoundToInt((float)o.Heat) + "   Renown " + Mathf.RoundToInt((float)o.Renown) +
                            " (" + Game.RenownNames[Game.RenownTier(o.Renown)] + ")   Districts " + g.DistrictsHeld(Orgs.Player), _small, GUILayout.Width(640));
            string[] speeds = { "||", "x1", "x4", "x16", "x60" };
            for (int i = 0; i < speeds.Length; i++)
            {
                bool on = runner!.speedIndex == i;
                if (GUILayout.Toggle(on, speeds[i], GUI.skin.button, GUILayout.Width(38)) && !on)
                    runner.speedIndex = i;
            }
            GUILayout.Space(12);
            foreach (Panel p in new[] { Panel.Crew, Panel.Empire, Panel.Market, Panel.Orders, Panel.Supply, Panel.Log, Panel.Console, Panel.Menu, Panel.Help })
                if (GUILayout.Toggle(_panel == p, p.ToString(), GUI.skin.button, GUILayout.Width(70)) != (_panel == p))
                    _panel = _panel == p ? Panel.None : p;
            if (GUILayout.Button("Find me", GUILayout.Width(70)) && cam != null && g.Main != null)
                cam.FocusOn(MapView.ToWorld(g.Main.X, g.Main.Y));
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void LeftColumn(Game g)
        {
            GUILayout.BeginArea(new Rect(8, 46, 400, Screen.height - 230));
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(g.Phase == Phase.Prologue ? "Rafa's errand" : "This week", _title);
            GUILayout.Label(g.Objective(), _small);
            if (g.Phase == Phase.Prologue && talkStory != null && g.Main?.At == "club" && GUILayout.Button("Talk to Rafa"))
                Talk("rafa");
            GUILayout.EndVertical();
            Party? p = g.Main;
            if (p != null)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(p.At.Length > 0 ? "At " + g.Site(p.At).Name : "On the road to " + (p.Dest.Length > 0 ? g.Site(p.Dest).Name : "?"), _title);
                GUILayout.Label("Men " + p.Troops[0] + "/" + p.Troops[1] + "/" + p.Troops[2] + " of " + g.PartyLimit(p) +
                                "   " + (p.Vehicles.Count == 0 ? "on foot" : string.Join(", ", p.Vehicles)) +
                                "\nCargo " + g.Cargo(p) + "/" + g.MaxCapacity(p) + " lb " + Cargo(g, p) + "   Cash " + Game.Money(g.Cash(p)), _small);
                GUILayout.EndVertical();
                if (p.At.Length > 0)
                    PlacePanel(g, p);
            }
            GUILayout.EndArea();
        }

        private static string Cargo(Game g, Party p)
        {
            var parts = new List<string>();
            foreach (string good in Goods.Ids)
                if (g.Carrying(p, good) > 0)
                    parts.Add(g.Carrying(p, good) + " " + good);
            return parts.Count > 0 ? "(" + string.Join(", ", parts) + ")" : "";
        }

        /// <summary>What the place offers, with a button for each thing that can be done here.</summary>
        private void PlacePanel(Game g, Party p)
        {
            Site s = g.Site(p.At);
            _placeScroll = GUILayout.BeginScrollView(_placeScroll, GUI.skin.box);
            GUILayout.Label(Sh!.Here(), _small);
            GUILayout.BeginHorizontal();
            GUILayout.Label("lb", GUILayout.Width(18));
            _amount = GUILayout.TextField(_amount, GUILayout.Width(60));
            GUILayout.Label("$", GUILayout.Width(12));
            _cash = GUILayout.TextField(_cash, GUILayout.Width(70));
            GUILayout.EndHorizontal();
            Market? m = s.District.Length > 0 ? g.MarketIn(s.District) : null;
            bool town = s.Kind == SiteKind.Town && m != null;
            StashState? st = g.Stash(s.Id);
            bool myStash = st != null && st.Owner == Orgs.Player;
            foreach (string good in Goods.Ids)
            {
                bool sells = Array.IndexOf(s.Def.Sells, good) >= 0;
                bool carrying = g.Carrying(p, good) > 0;
                bool stored = myStash && g.Stock.Get(Ledger.Stash(s.Id), good) > 0;
                if (!sells && !(town && carrying) && !(myStash && (carrying || stored)))
                    continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label(good, GUILayout.Width(70));
                if (sells && GUILayout.Button("Buy")) Act("buy " + good + " " + _amount);
                if (town && carrying && GUILayout.Button("Sell")) Act("sell " + good + " " + _amount);
                if (town && carrying && GUILayout.Button("Sell all")) Act("sell " + good + " all");
                if (myStash && carrying && GUILayout.Button("Store all")) Act("store " + good + " all");
                if (stored && GUILayout.Button("Take")) Act("take " + good + " " + _amount);
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (g.OwnerOfHq(s.Id) == Orgs.Player)
            {
                if (GUILayout.Button("Deposit all")) Act("deposit all");
                if (GUILayout.Button("Withdraw $")) Act("withdraw " + _cash);
                if (GUILayout.Button("Garage")) Act("garage");
            }
            if (myStash && GUILayout.Button("Collect")) Act("collect");
            GUILayout.EndHorizontal();
            if (town)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Recruit kids")) Act("recruit kid " + _men);
                if (GUILayout.Button("Recruit soldiers")) Act("recruit soldier " + _men);
                _men = GUILayout.TextField(_men, GUILayout.Width(30));
                if (m!.ForHire.Length > 0 && GUILayout.Button("Hire " + g.Person(m.ForHire).Name)) Act("hire");
                GUILayout.EndHorizontal();
            }
            if (st != null)
            {
                GUILayout.BeginHorizontal();
                if (st.Owner.Length == 0 && GUILayout.Button("Buy this stash")) Act("stash");
                if (myStash && GUILayout.Button("Hire a dealer")) Act("dealers 1");
                if (myStash && GUILayout.Button("Leave guards")) Act("guard " + _men);
                GUILayout.EndHorizontal();
            }
            foreach (VehicleKind v in Vehicles.All)
                if (Array.IndexOf(s.Def.Shops, v.SoldAt) >= 0 && GUILayout.Button("Buy " + v.Name + " (" + Game.Money(v.Price) + ", " + v.Capacity + " lb)"))
                    Act("vehicle " + v.Id);
            foreach (BusinessState b in g.Businesses)
                if (b.Def.Town == s.Id && b.Owner.Length == 0 && GUILayout.Button("Buy front: " + b.Def.Name + " (" + Game.Money(b.Def.Price) + ")"))
                    Act("front " + b.Def.Id);
            SupplyButtons(g, p, s, myStash);
            // E4e: nights at our clubs and hotels in this town, and the Hotel Cielo's stake and cage.
            foreach (BusinessState b in g.Businesses)
            {
                if (b.Def.Town != s.Id || b.Owner != Orgs.Player || (b.Def.Kind != "club" && b.Def.Kind != "hotel"))
                    continue;
                GUILayout.Label(b.Def.Name + (b.Night.Length > 0 ? ": " + b.Night + " booked for 20:00" : ": no night booked"), _small);
                if (talkStory != null && GUILayout.Button("Talk to Nando")) Talk("club");
                if (b.Night.Length == 0)
                {
                    GUILayout.BeginHorizontal();
                    foreach (NightKind k in Game.NightKinds)
                        if (GUILayout.Button(k.Id + " (" + Game.Money(k.Cost) + ")"))
                            Act("night " + b.Def.Id + " " + k.Id);
                    GUILayout.EndHorizontal();
                }
            }
            if (s.Id == Game.CasinoTown && g.CasinoOn)
            {
                GUILayout.Label(g.CasinoText(Orgs.Player), _small);
                if (talkStory != null && GUILayout.Button("Talk to Ochoa at the cage")) Talk("casino");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Cage $")) Act("cage " + _cash);
                if (GUILayout.Button("Buy a tenth (" + Game.Money(Game.TenthPrice) + ")")) Act("stake 1");
                if (GUILayout.Button("Collect")) Act("casino collect");
                GUILayout.EndHorizontal();
            }
            foreach (Party q in g.Parties)
                if (q != p && q.At == s.Id && q.Org == Orgs.Player && GUILayout.Button("Merge " + q.Name))
                    Act("merge " + q.Id);
            GUILayout.EndScrollView();
        }

        /// <summary>Hijack a load in reach (supply S2), and start an import to this stash where the player ships (S3).</summary>
        private void SupplyButtons(Game g, Party p, Site s, bool myStash)
        {
            if (!g.SupplyOn)
                return;
            foreach (Shipment sh in g.Shipments)
            {
                if (sh.For == Orgs.Player)
                    continue;
                var (x, y) = g.ShipmentPos(sh);
                if (WorldMap.Dist(p.X, p.Y, x, y) <= Game.HijackRange
                    && GUILayout.Button("Hijack " + sh.Id + (sh.Landed ? " (unloading)" : " (at sea)")))
                    Act("hijack " + sh.Id);
            }
            if (!myStash)
                return;
            foreach (var o in Game.Origins)
            {
                if (o.Template.Length == 0 || g.TierWith(Orgs.Player, o.Account) < SupplyTier.Importer)
                    continue;
                SupplyLane? lane = Game.Lane(o.Template);
                if (lane == null || (lane.Sea && !s.Def.Coastal))
                    continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label("Import from " + o.Name, _small, GUILayout.Width(170));
                foreach (string good in lane.Goods)
                    if (GUILayout.Button(good)) Act("import " + o.Key + " " + s.Id + " " + good + " " + _amount);
                GUILayout.EndHorizontal();
            }
        }

        /// <summary>The supply panel: loads on their way in, standing with each origin, and the player's imports.</summary>
        private void SupplyPanel(Game g)
        {
            _panelScroll = GUILayout.BeginScrollView(_panelScroll);
            GUILayout.Label(g.SupplyOn ? Sh!.Do("standing") + "\n\n" + Sh!.Do("shipments")
                : "The sources sell from bottomless stock: there are no loads to follow or hijack.", _small);
            GUILayout.EndScrollView();
            foreach (ImportPlan i in g.Imports)
                if (i.Org == Orgs.Player)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(i.Lb + " lb " + i.Good + " a week from " + Game.OriginName(i.Origin) + " to " + g.Site(i.Stash).Name, _small);
                    if (GUILayout.Button("Stop", GUILayout.Width(60))) Act("import stop " + i.Origin.Substring(i.Origin.IndexOf(':') + 1));
                    GUILayout.EndHorizontal();
                }
        }

        private void Feed()
        {
            GUILayout.BeginArea(new Rect(8, Screen.height - 178, 640, 170), GUI.skin.box);
            _logScroll = GUILayout.BeginScrollView(_logScroll);
            int from = Mathf.Max(0, _feed.Count - 12);
            var sb = new StringBuilder();
            for (int i = from; i < _feed.Count; i++)
                sb.Append(_feed[i]).Append('\n');
            GUILayout.Label(sb.ToString(), _small);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        /// <summary>Opens an ink scene (E4e-3). Its actions go through the same console commands as the buttons.</summary>
        private void Talk(string knot, string who = "")
        {
            if (Sh == null || talkStory == null)
                return;
            _talk = new Scene(Sh, talkStory.text, knot, 0, who);
            _talkScroll = Vector2.zero;
        }

        private void TalkWindow(int id)
        {
            Scene t = _talk!;
            _talkScroll = GUILayout.BeginScrollView(_talkScroll);
            GUILayout.Label(t.Text, _small);
            GUILayout.EndScrollView();
            for (int i = 0; i < t.Choices.Count; i++)
                if (GUILayout.Button(t.Choices[i]))
                {
                    int acts = t.Acts.Count;
                    t.Choose(i);
                    for (int a = acts; a < t.Acts.Count; a++)
                    {
                        string r = t.Acts[a].Substring(t.Acts[a].IndexOf('\n') + 1);
                        int nl = r.IndexOf('\n');
                        Toast(nl >= 0 ? r.Substring(0, nl) : r);
                    }
                    break;
                }
            if (GUILayout.Button(t.Done ? "Close" : "Walk away"))
                _talk = null;
        }

        private void EncounterWindow(int id)
        {
            Game g = G!;
            GUILayout.Label(Sh!.EncounterText(), _small);
            Encounter e = g.Pending!;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Fight")) Answer(Game.Choice.Fight);
            if (GUILayout.Button("Flee (" + Mathf.RoundToInt((float)(e.FleeChance * 100)) + "%)")) Answer(Game.Choice.Flee);
            if (e.BribeCost > 0 && GUILayout.Button("Bribe " + Game.Money(e.BribeCost))) Answer(Game.Choice.Bribe);
            if (e.Law && GUILayout.Button("Surrender")) Answer(Game.Choice.Surrender);
            GUILayout.EndHorizontal();
        }

        private void Answer(Game.Choice c)
        {
            Result r = G!.Answer(c);
            Toast(r.ToString());
        }

        // ---------------------------------------------------------------- the map: labels and clicks

        private void DrawLabels(Game g)
        {
            Camera? c = Camera.main;
            if (c == null || runner?.Map == null)
                return;
            bool near = cam != null && cam.distance < 160;
            foreach (Site s in runner.Map.Sites)
            {
                bool always = s.Kind == SiteKind.Town || s.Kind == SiteKind.Hq;
                if (!always && !near && s.Id != _selectedSite)
                    continue;
                Vector3 sp = c.WorldToScreenPoint(MapView.ToWorld(s.X, s.Y, 1.5f));
                if (sp.z <= 0)
                    continue;
                string text = s.Id == _selectedSite ? "<b>" + s.Name + "</b>" : s.Name;
                GUI.Label(new Rect(sp.x - 80, Screen.height - sp.y - 26, 160, 20), text, Centered());
                // A buyer's order waiting here (E4a): what, how much and how long.
                foreach (BuyerOrder o in g.BuyerOrders)
                    if (o.Town == s.Id)
                    {
                        string order = "<color=#ffd54a>" + (o.Rush ? "RUSH " : "") + (o.Lb - o.Filled) + " lb " + o.Good + ", "
                                       + Game.TravelTime(Math.Max(0, o.Due - g.T)) + "</color>";
                        GUI.Label(new Rect(sp.x - 100, Screen.height - sp.y - 44, 200, 20), order, Centered());
                    }
            }
            if (near)
                foreach (Shipment sh in g.Shipments)
                {
                    var (x, y) = g.ShipmentPos(sh);
                    Vector3 lp = c.WorldToScreenPoint(MapView.ToWorld(x, y, 2.4f));
                    if (lp.z > 0)
                        GUI.Label(new Rect(lp.x - 80, Screen.height - lp.y - 18, 160, 20), "<color=#f2d873>load " + sh.Id + (sh.Lb > 0 ? ", " + sh.Lb + " lb " + sh.Good : "") + "</color>", Centered());
                }
            Party? me = g.Main;
            foreach (Party q in g.Parties)
            {
                if (q.Id == g.PlayerParty || me == null)
                    continue;
                if (!near && q.Id != _selectedParty)
                    continue;
                Vector3 sp = c.WorldToScreenPoint(MapView.ToWorld(q.X, q.Y, 2.6f));
                if (sp.z <= 0)
                    continue;
                GUI.Label(new Rect(sp.x - 80, Screen.height - sp.y - 18, 160, 20), q.Name + " (" + q.Heads() + ")", Centered());
            }
        }

        private GUIStyle? _centered;

        private GUIStyle Centered()
        {
            if (_centered == null)
                _centered = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11, richText = true };
            return _centered;
        }

        private bool OverUi(Vector2 mouse)
        {
            if (mouse.y < 42 || (mouse.x < 410 && mouse.y < Screen.height - 180) || (mouse.x < 650 && mouse.y > Screen.height - 180))
                return true;
            if (_panel != Panel.None && mouse.x > Screen.width - 522)
                return true;
            if ((_selectedSite.Length > 0 || _selectedParty.Length > 0) && new Rect(Screen.width / 2 - 170, Screen.height - 210, 340, 160).Contains(mouse))
                return true;
            return G?.Pending != null;
        }

        private void HandleMapClicks(Game g)
        {
            Event e = Event.current;
            if (e.type != EventType.MouseDown || (e.button != 0 && e.button != 1) || OverUi(e.mousePosition))
                return;
            Camera? c = Camera.main;
            if (c == null || runner?.Map == null)
                return;
            string site = "", party = "";
            float best = 26f * 26f;
            foreach (Site s in runner.Map.Sites)
            {
                float d = ScreenDist2(c, MapView.ToWorld(s.X, s.Y, 1f), e.mousePosition);
                if (d < best)
                {
                    best = d;
                    site = s.Id;
                }
            }
            float bestParty = 22f * 22f;
            foreach (Party q in g.Parties)
            {
                if (q.Id == g.PlayerParty)
                    continue;
                float d = ScreenDist2(c, MapView.ToWorld(q.X, q.Y, 1.4f), e.mousePosition);
                if (d < bestParty)
                {
                    bestParty = d;
                    party = q.Id;
                }
            }
            if (e.button == 0)
            {
                _selectedSite = party.Length > 0 && bestParty < best ? "" : site;
                _selectedParty = _selectedSite.Length > 0 ? "" : party;
                e.Use();
            }
            else if (site.Length > 0 && g.Main != null)
            {
                Toast(g.MoveTo(Orgs.Player, g.Main.Id, site).ToString());
                e.Use();
            }
        }

        private static float ScreenDist2(Camera c, Vector3 world, Vector2 guiMouse)
        {
            Vector3 sp = c.WorldToScreenPoint(world);
            if (sp.z <= 0)
                return float.MaxValue;
            var p = new Vector2(sp.x, Screen.height - sp.y);
            return (p - guiMouse).sqrMagnitude;
        }

        private void SelectionWindow(int id)
        {
            Game g = G!;
            if (_selectedSite.Length > 0)
            {
                Site s = g.Site(_selectedSite);
                District? d = s.District.Length > 0 ? runner!.Map!.District(s.District) : null;
                Market? m = d != null ? g.MarketIn(d.Id) : null;
                GUILayout.Label("<b>" + s.Name + "</b> (" + s.Kind.ToString().ToLowerInvariant() + (d != null ? ", " + d.Name : "") + ")", _small);
                if (m != null)
                    GUILayout.Label("Held by " + (m.Holder.Length > 0 ? Orgs.Get(m.Holder).Name : "nobody") + "; heat " + Mathf.RoundToInt((float)m.Heat), _small);
                StashState? st = g.Stash(s.Id);
                if (st != null)
                    GUILayout.Label("Stash: " + (st.Owner.Length > 0 ? Orgs.Get(st.Owner).Name : "for sale"), _small);
                GUILayout.BeginHorizontal();
                if (g.Main != null && GUILayout.Button("Travel here"))
                    Toast(g.MoveTo(Orgs.Player, g.Main.Id, s.Id).ToString());
                if (s.Def.Sells.Length > 0 && GUILayout.Button("Supply from"))
                    _supplyFrom = s.Id;
                if ((st != null || s.Kind == SiteKind.Town) && GUILayout.Button("Supply to"))
                    _supplyTo = s.Id;
                if (GUILayout.Button("Close"))
                    _selectedSite = "";
                GUILayout.EndHorizontal();
            }
            else if (_selectedParty.Length > 0)
            {
                Party? q = g.FindParty(_selectedParty);
                if (q == null)
                {
                    _selectedParty = "";
                    return;
                }
                GUILayout.Label("<b>" + q.Name + "</b> (" + Orgs.Get(q.Org).Name + ")", _small);
                GUILayout.Label(q.Heads() + " men, strength " + Mathf.RoundToInt((float)g.Strength(q)) + (q.Vehicles.Count > 0 ? ", " + string.Join(", ", q.Vehicles) : ", on foot"), _small);
                GUILayout.BeginHorizontal();
                if (q.Org != Orgs.Player && g.Main != null && GUILayout.Button("Attack"))
                    Toast(g.Attack(Orgs.Player, g.Main.Id, q.Id).ToString());
                if (q.Org == Orgs.Player && GUILayout.Button("Give orders"))
                {
                    _orderParty = q.Id;
                    _panel = Panel.Orders;
                }
                if (GUILayout.Button("Close"))
                    _selectedParty = "";
                GUILayout.EndHorizontal();
            }
        }

        // ---------------------------------------------------------------- panels

        private void PanelWindow(int id)
        {
            Game g = G!;
            switch (_panel)
            {
                case Panel.Crew:
                case Panel.Empire:
                case Panel.Help:
                    // What the name is worth (infamy, D-102) and how hard the rivals push back (D-124), as the console's status says it.
                    if (_panel == Panel.Empire && g.Phase != Phase.Prologue)
                    {
                        GUILayout.Label("<b>The name:</b> " + g.InfamyLine(Orgs.Player), _small);
                        GUILayout.Label("<b>The reach:</b> " + g.PushbackLine(), _small);
                    }
                    _panelScroll = GUILayout.BeginScrollView(_panelScroll);
                    GUILayout.Label(_panel == Panel.Help ? HelpText : Sh!.Do(_panel == Panel.Crew ? "crew" : "empire"), _small);
                    GUILayout.EndScrollView();
                    if (_panel == Panel.Empire)
                    {
                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button("Borrow from the Morettis")) Act("borrow");
                        if (GUILayout.Button("Repay")) Act("repay");
                        if (GUILayout.Button("Truce: Cuervos")) Act("truce cuervos");
                        if (GUILayout.Button("Truce: Morettis")) Act("truce moretti");
                        if (talkStory != null && GUILayout.Button("Talk to Tino")) Talk("week");
                        GUILayout.EndHorizontal();
                        // E4b's prisoners, either side of the table: talk it over, or the plain commands.
                        foreach (Captive c in g.Captives)
                        {
                            if (c.HeldBy != Orgs.Player && c.From != Orgs.Player)
                                continue;
                            GUILayout.BeginHorizontal();
                            bool ours = c.From == Orgs.Player;
                            GUILayout.Label((ours ? g.Org(c.HeldBy).Name + " hold " : "We hold ") + g.CaptiveText(c) + (ours ? " of ours" : " of " + g.Org(c.From).Name)
                                            + ": " + Game.Money(g.RansomPrice(c)), _small);
                            if (talkStory != null && GUILayout.Button("Talk", GUILayout.Width(50))) Talk("captives", c.Id);
                            if (GUILayout.Button("Ransom", GUILayout.Width(70))) Act("ransom " + c.Id);
                            if (!ours && GUILayout.Button("Release", GUILayout.Width(70))) Act("release " + c.Id);
                            GUILayout.EndHorizontal();
                        }
                    }
                    if (_panel == Panel.Crew)
                    {
                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button("Promote a man")) Act("promote");
                        if (GUILayout.Button("Recruit kids at HQ")) Act("hqrecruit kid " + _men);
                        if (GUILayout.Button("Order a pickup to HQ")) Act("order pickup");
                        GUILayout.EndHorizontal();
                        if (talkStory != null)
                        {
                            GUILayout.BeginHorizontal();
                            foreach (Person lt in g.People)
                                if (lt.Alive && lt.Org == Orgs.Player && !lt.Boss && lt.Id != g.PlayerPerson && GUILayout.Button("Talk to " + lt.Name))
                                    Talk("lieutenant", lt.Id);
                            GUILayout.EndHorizontal();
                        }
                    }
                    break;
                case Panel.Market:
                    _panelScroll = GUILayout.BeginScrollView(_panelScroll);
                    GUILayout.Label(Sh!.Do("market"), _small);
                    GUILayout.EndScrollView();
                    PriceWar? war = g.War;
                    if (war != null && war.Kind != WarKind.Cut && g.DealersIn(Orgs.Player, war.District) > 0)
                    {
                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button("Match their price")) Act("war match");
                        if (GUILayout.Button("Hold the stock")) Act("war hold");
                        if (GUILayout.Button("Sell as usual")) Act("war none");
                        GUILayout.EndHorizontal();
                    }
                    break;
                case Panel.Orders:
                    OrdersPanel(g);
                    break;
                case Panel.Supply:
                    SupplyPanel(g);
                    break;
                case Panel.Log:
                    _panelScroll = GUILayout.BeginScrollView(_panelScroll);
                    GUILayout.Label(Sh!.Do("log 60"), _small);
                    GUILayout.EndScrollView();
                    break;
                case Panel.Console:
                    _consoleScroll = GUILayout.BeginScrollView(_consoleScroll);
                    GUILayout.Label(_consoleOut, _small);
                    GUILayout.EndScrollView();
                    GUI.SetNextControlName("console");
                    bool enter = Event.current.type == EventType.KeyDown && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)
                                 && GUI.GetNameOfFocusedControl() == "console";
                    _console = GUILayout.TextField(_console);
                    if ((enter || GUILayout.Button("Run")) && _console.Trim().Length > 0)
                    {
                        _consoleOut = "> " + _console + "\n" + Sh!.Do(_console) + "\n\n" + _consoleOut;
                        if (_consoleOut.Length > 20000)
                            _consoleOut = _consoleOut.Substring(0, 20000);
                        _console = "";
                        _consoleScroll = Vector2.zero;
                    }
                    break;
                case Panel.Menu:
                    GUILayout.Label("Saves are kept in " + runner!.SaveDir, _small);
                    GUILayout.BeginHorizontal();
                    _saveName = GUILayout.TextField(_saveName, GUILayout.Width(160));
                    if (GUILayout.Button("Save")) Toast(runner.Save(_saveName));
                    if (GUILayout.Button("Load")) Toast(runner.Load(_saveName));
                    GUILayout.EndHorizontal();
                    GUILayout.Space(10);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Seed", GUILayout.Width(40));
                    _seed = GUILayout.TextField(_seed, GUILayout.Width(80));
                    if (GUILayout.Button("New game") && int.TryParse(_seed, out int sd))
                        runner.NewGame(sd);
                    GUILayout.EndHorizontal();
                    GUILayout.Space(10);
                    if (GUILayout.Button("Quit"))
                        Application.Quit();
                    break;
            }
            GUI.DragWindow();
        }

        private void OrdersPanel(Game g)
        {
            _panelScroll = GUILayout.BeginScrollView(_panelScroll);
            GUILayout.Label("<b>Lieutenants</b>", _small);
            foreach (Person l in g.People)
            {
                if (l.Org != Orgs.Player || !l.Alive || l.Boss)
                    continue;
                Party? led = g.FindParty(l.Party);
                GUILayout.BeginHorizontal();
                GUILayout.Label(l.Name + (led != null ? " leads " + led.Name : l.Party.StartsWith("with:", StringComparison.Ordinal) ? " rides with you" : " waits at the club"), _small, GUILayout.Width(250));
                if (led == null && GUILayout.Button("Muster with " + _men + " men"))
                    Act("muster " + l.Id + " " + _men);
                if (led != null && GUILayout.Button("Select"))
                    _orderParty = led.Id;
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("Men to muster", GUILayout.Width(100));
            _men = GUILayout.TextField(_men, GUILayout.Width(40));
            GUILayout.EndHorizontal();
            Party? p = g.FindParty(_orderParty);
            if (p != null && p.Org == Orgs.Player)
            {
                GUILayout.Space(8);
                GUILayout.Label("<b>" + p.Name + "</b>: " + p.Heads() + " men, order " + p.Order.Kind.ToString().ToLowerInvariant() +
                                (p.Order.Blocked.Length > 0 ? " (blocked: " + p.Order.Blocked + ")" : ""), _small);
                string sel = _selectedSite;
                GUILayout.Label("Pick a place on the map, then an order. Supply run: " + Name(g, _supplyFrom) + " to " + Name(g, _supplyTo) + ", " + _amount + " lb of " + _supplyGood, _small);
                GUILayout.BeginHorizontal();
                foreach (string good in Goods.Ids)
                    if (GUILayout.Toggle(_supplyGood == good, good, GUI.skin.button))
                        _supplyGood = good;
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (_supplyFrom.Length > 0 && _supplyTo.Length > 0 && GUILayout.Button("Supply run (store)"))
                    Act("send " + p.Id + " supply " + _supplyFrom + " " + _supplyTo + " " + _supplyGood + " " + _amount);
                if (_supplyFrom.Length > 0 && _supplyTo.Length > 0 && GUILayout.Button("Supply run (sell)"))
                    Act("send " + p.Id + " supply " + _supplyFrom + " " + _supplyTo + " " + _supplyGood + " " + _amount + " sell");
                if (GUILayout.Button("Collect cash")) Act("send " + p.Id + " collect");
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                GUI.enabled = sel.Length > 0;
                if (GUILayout.Button("Move to")) Act("send " + p.Id + " move " + sel);
                if (GUILayout.Button("Garrison")) Act("send " + p.Id + " garrison " + sel);
                if (GUILayout.Button("Raid")) Act("send " + p.Id + " raid " + sel);
                if (GUILayout.Button("Patrol district") && sel.Length > 0) Act("send " + p.Id + " patrol " + g.Site(sel).District);
                GUI.enabled = true;
                if (GUILayout.Button("Stop")) Act("send " + p.Id + " stop");
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        private static string Name(Game g, string site) => site.Length > 0 ? g.Site(site).Name : "(not set)";

        private const string HelpText =
            "<b>Skyrunner</b>: Costa Brava, 1980. Run your crew across the island.\n\n" +
            "Left click a place or a party to select it; right click a place to travel there. WASD or the arrows pan, the wheel " +
            "zooms, Q and E turn, the middle button drags. The speed buttons run time from paused to x60 (one real second is " +
            "that many game minutes).\n\n" +
            "Buy at the sources (green), sell in the towns, store in your stashes. Police and rival crews stop you on the road: " +
            "fight, flee, bribe or surrender. Bring money home to the club's safe; fronts launder it into the bank each morning, " +
            "above the safe's float. Hold districts with stashes, dealers and men, and they pay tribute weekly.\n\n" +
            "Lieutenants: muster them with men in the Orders panel, then select a source and a stash on the map (Supply from, " +
            "Supply to) and send them on a supply run, or to garrison, raid or patrol.\n\n" +
            "Loads (when supply is on): the gold hulls and spheres on the map are loads on their way in. Get a boat within 1.5 km " +
            "at sea, or stand at the source while one unloads, to hijack it. Buy enough from an origin and it will ship to your " +
            "stash: the Supply panel shows your standing and your imports.\n\n" +
            "Every command of the console client works in the Console panel (help lists them).";
    }
}
