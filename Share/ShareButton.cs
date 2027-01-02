using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Forecast;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Share;

// The "Share run" button on the victory and death screens (NGameOverScreen), with a small message panel above
// it. Pressing it reads Spire Sync's status file and does what ShareAction says: open spiresync://share/<run_id>
// and copy <server>/runs/<run_id> (a short note), or explain how to get there (a panel that stays until closed
// or Share is pressed again). The mod itself makes no network calls.
//
// "Share fight" (SetFight) shares one fight of the run: it sits next to Share run on the game-over screen (the
// run's last written fight) and, in the Summary spot, inside the end-of-combat summary panel's title row, left of
// its close button (Update's `button`: SummaryLayout's Share box), as part of that panel. It opens spiresync://share/<run_id>?fight=<index>&floor=<floor> and copies the fight's page only
// once the app reports that the server has it (ShareAction.FollowFight); unlike a run share, that wait goes on
// while the button is hidden, so the link still arrives after the player moves on.
//
// Placement (ShareLayout.Pair): fixed spots beside the game's own button row, bottom-centre (the union of the
// resting rects of all its row buttons: Continue, Leaderboard, Main Menu, View Run, shown or not): Share run
// right of the row, Share fight under Share run, the same on every page of the game-over screen, so the pair
// never moves or rearranges there. Every button is an icon-only gold square with the share glyph (an open-top box
// with an arrow rising out of it), its name ("Share run" / "Share fight") in a hover label; it glows gently for its
// first few seconds. In the Summary spot its message panel sits inside the bottom of the summary panel, so it never
// covers the rewards list or the Proceed arrow.
//
// Like the other views it sits on its own high CanvasLayer and reads the mouse by polling (press and release
// over the same target is a click), since GUI input doesn't reliably reach controls on these layers. Its
// controls still stop the mouse when GUI input does arrive, so a click doesn't fall through to the screen.
// Never throws; nothing here allocates per frame once a screen is bound and styled.
internal sealed class ShareButton
{
    private const double NoteSeconds = 6.0;
    private const ulong PollMs = 1000;    // how often the status file is re-read while a share is followed

    private static Color Ink => Design.ShareInk;          // label on gold
    private static readonly Color FaceIdle = UiTheme.BrandGold;
    private static Color FaceHover => Design.ShareHover;
    private static Color FacePressed => Design.SharePressed;
    private static Color Rim => Design.ShareRim;
    private static readonly Color RimHover = UiTheme.Cream;

    // The game's buttons, by unique name in game_over_screen.tscn. The first is where the row starts out.
    private static readonly string[] AnchorNames = { "%ContinueButton", "%MainMenuButton", "%LeaderboardButton", "%ViewRunButton" };

    // One gold square: its halo, face and share glyph (drawn on the glyph's Draw signal). `Text` is its hover label.
    private sealed class Face
    {
        public readonly Panel Glow, Btn;
        public readonly Control Icon;
        public readonly string Text;
        public Box At;                           // where it was last placed, viewport px
        public ulong ShownAtMs;                  // when it first appeared on this screen (0 = not yet)

        public Face(Control root, string text, StyleBoxFlat glow, StyleBoxFlat idle)
        {
            Text = text;
            Glow = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
            Glow.AddThemeStyleboxOverride("panel", glow);
            root.AddChild(Glow);
            Btn = new Panel { MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
            Th.Stylebox(Btn, "panel", idle);
            root.AddChild(Btn);
            // A plain Control drawn from its Draw signal (the mod has no Godot source generators, so a _Draw
            // override on a subclass would not be called). Godot only redraws it on QueueRedraw or a resize.
            Icon = new Control { Name = "ShareIcon", MouseFilter = Control.MouseFilterEnum.Ignore };
            Icon.Draw += () => DrawIcon(Icon);
            Btn.AddChild(Icon);
        }

        public bool Covers(Vector2 p) => Btn.Visible && Btn.GetGlobalRect().HasPoint(p);

        public void Hide()
        {
            if (Btn.Visible) Btn.Visible = false;
            if (Glow.Visible) Glow.Visible = false;
            ShownAtMs = 0;
        }
    }

    private readonly ShareSpot _spot0;   // where this instance lives
    private readonly CanvasLayer _layer;
    private readonly Control _root;
    private readonly Face? _run;         // Share run: game-over screen only
    private readonly Face _fight;        // Share fight: shown while a fight is set
    private readonly StyleBoxFlat _sIdle, _sHover, _sPressed, _sGlow;
    private readonly Panel _msg;
    private readonly Label _msgText;
    private readonly Panel _get;
    private readonly Label _getLabel;
    private readonly Label _close;
    private readonly Panel _tip;         // the hover label: which button this is
    private readonly Label _tipText;

    // The bound screen: its buttons with their resting positions (in the screen's own coordinates), and the
    // content the button must stay off.
    private Control? _screen;
    private readonly Control?[] _anchors = new Control?[AnchorNames.Length];
    private readonly Vector2[] _rest = new Vector2[AnchorNames.Length];   // resting position
    private readonly Vector2[] _restSize = new Vector2[AnchorNames.Length]; // size at rest (hover grows it)
    private readonly Box[] _restBoxes = new Box[AnchorNames.Length];
    // The row, computed once per screen, viewport size and UI scale (never on a button showing or hiding).
    private Box _row;
    private bool _rowValid;
    private Vector2 _rowVp;
    private float _rowScale;
    private Transform2D _rowXf;      // the screen transform the row was computed with (shake excluded)
    private readonly bool[] _restOk = new bool[AnchorNames.Length];   // a real _showPosition and size were read
    private RowFreeze _freeze;       // until frozen the rests are re-read and the button stays hidden
    private ulong _boundAtMs;

    // The game buttons' private `_showPosition` field, looked up once per button type (null = none).
    private static readonly System.Collections.Generic.Dictionary<Type, FieldInfo?> _showField = new();

    private string _runId = "";
    private int? _fightIndex;        // the fight Share fight shares (null = no Share fight button)
    private int? _fightFloor;
    private Box _anchor;             // Summary spot: the summary panel's frame, in viewport pixels
    private Box _slot;               // Summary spot: Share fight's square in the panel's title row, in viewport pixels
    private Box _avoid;              // Summary spot: the summary's close button, which the hover label never covers
    private string? _message;        // the panel's text; null = no panel
    private bool _showGetApp;
    private bool _closable;
    private ulong _noteUntilMs;      // a transient note hides itself at this time (0 = stays)
    // Following a share after a press (ShareAction.Follow / FollowFight): until Done, re-read the status file
    // every PollMs.
    private bool _following;
    private long _followToken;       // this button's press in ShareFollow: a newer press anywhere ends the follow
    private bool _followFight;       // the share followed is a fight's (_followIndex), whose link is copied at the end
    private int _followIndex;
    private string? _followLink;
    private DateTimeOffset _pressedAt;
    private long _pressedAtUnix;     // the press, unix seconds (floored): older share entries are ignored
    private ulong _pressedAtMs;      // moved forward by time spent hidden, so the clock pauses while hidden
    private ulong _hiddenAtMs;       // when the button was hidden while following a run share (0 = shown)
    private ulong _nextPollMs;
    private bool _shareReported;     // some read since the press saw a `share` key (an app that reports)
    private bool _downLast;
    private Target _armed;           // what the mouse went down on
    private Target _over;            // what the mouse is over, as of the last frame

    private float _styledScale = -1f;      // the scale the button was last styled for
    private float _styledSide = -1f;       // and its side
    private float _tipStyledScale = -1f;
    private string? _tipFor;
    private float _msgStyledScale = -1f;
    private int _msgFs;                       // the message's font size as last styled (shrunk to fit the summary)
    private (float Sc, string? For, Box Anchor, Box Slot) _msgFitKey;   // what _msgFs was fitted to
    private string? _msgStyledFor;
    private bool _closeLit;

    private enum Target { None, Run, Fight, GetApp, Close }

    public ShareButton(Node root, ShareSpot spot = ShareSpot.GameOver)
    {
        _spot0 = spot;
        _layer = new CanvasLayer { Layer = 130, Name = spot == ShareSpot.GameOver ? "Sts2DamageChartsShare" : "Sts2DamageChartsShareFight", Visible = false };
        root.AddChild(_layer);
        _root = new Control { Name = "Share", MouseFilter = Control.MouseFilterEnum.Ignore };
        _layer.AddChild(_root);

        _sIdle = new StyleBoxFlat();
        _sHover = new StyleBoxFlat();
        _sPressed = new StyleBoxFlat();
        _sGlow = new StyleBoxFlat { DrawCenter = false };

        if (spot == ShareSpot.GameOver) _run = new Face(_root, "Share run", _sGlow, _sIdle);
        _fight = new Face(_root, "Share fight", _sGlow, _sIdle);

        _msg = PanelFrame.Make();   // the shared flat frame (P1)
        _msg.MouseFilter = Control.MouseFilterEnum.Stop;
        _msg.Visible = false;
        _root.AddChild(_msg);
        _msgText = UiTheme.MakeLabel(20, UiTheme.Cream);
        _msgText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _msg.AddChild(_msgText);
        _close = UiTheme.MakeLabel(20, UiTheme.Gray);
        _close.Text = "✕";
        _msg.AddChild(_close);
        _get = PanelFrame.Make();   // the "Get Spire Sync" box inside the message: the same frame
        _get.MouseFilter = Control.MouseFilterEnum.Ignore;
        _msg.AddChild(_get);
        _getLabel = UiTheme.MakeLabel(20, UiTheme.Gold);
        _getLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _getLabel.VerticalAlignment = VerticalAlignment.Center;
        _getLabel.Text = "Get Spire Sync";
        _get.AddChild(_getLabel);

        _tip = PanelFrame.Make();
        _tip.MouseFilter = Control.MouseFilterEnum.Ignore;
        _tip.Visible = false;
        _root.AddChild(_tip);
        _tipText = UiTheme.MakeLabel(20, UiTheme.Cream);
        _tipText.HorizontalAlignment = HorizontalAlignment.Center;
        _tipText.VerticalAlignment = VerticalAlignment.Center;
        _tip.AddChild(_tipText);
    }

    public bool IsValid() => GodotObject.IsInstanceValid(_layer);
    public void Dispose() { if (IsValid()) _layer.QueueFree(); }

    // A new game-over screen (or, in the Summary spot, a new fight's summary: screen null): start without a
    // panel, find the screen's buttons and content, glow again when shown. Stops following an earlier press.
    public void Reset(string runId, Node? screen)
    {
        _runId = runId;
        _message = null;
        StopFollowing();
        _hiddenAtMs = 0;
        _armed = Target.None;
        _downLast = true;   // a button still held from the previous screen isn't a press here
        _run?.Hide();
        _fight.Hide();
        _row = default;
        _rowValid = false;
        _freeze = default;
        _boundAtMs = Time.GetTicksMsec();
        if (screen != null) Bind(screen);
    }

    // The fight Share fight shares (index and floor in the run stats file), or null for no Share fight button.
    // Set each frame; it doesn't touch a share already being followed.
    public void SetFight(int? index, int? floor)
    {
        _fightIndex = index;
        _fightFloor = index != null ? floor : null;
    }

    // Called every frame while not shown. A fight share is still followed (its link is copied when the app
    // confirms it); a run share's follow clock pauses until the button is back.
    public void Hide()
    {
        if (IsValid() && _layer.Visible) _layer.Visible = false;
        if (_following && !_followFight && _hiddenAtMs == 0) _hiddenAtMs = Time.GetTicksMsec();
        _armed = Target.None;
        _downLast = true;   // a press that started while hidden isn't a click once shown
        if (_following && !ShareFollow.IsCurrent(_followToken)) Superseded();
        if (_following && _followFight && IsValid())
        {
            try { ulong now = Time.GetTicksMsec(); if (now >= _nextPollMs) Poll(now); }
            catch (Exception ex) { ErrorLog.Once("share fight progress", ex); }
        }
    }

    // Called every frame while the game-over screen (or, in the Summary spot, the summary) is on top. `anchor`:
    // the summary panel's frame, `button`: Share fight's square in its title row, both in viewport pixels (Summary
    // spot only).
    public void Update(bool mouseDown, Box anchor = default, Box button = default, Box avoid = default)
    {
        if (!IsValid()) return;
        try
        {
            if (!_layer.Visible) _layer.Visible = true;
            _anchor = anchor;
            _slot = button;
            _avoid = avoid;
            ulong now = Time.GetTicksMsec();
            if (_hiddenAtMs != 0)
            {
                // Back from hiding (a menu or run history was on top): the follow clock didn't run meanwhile.
                ulong away = now > _hiddenAtMs ? now - _hiddenAtMs : 0;
                _pressedAtMs += away;
                if (_noteUntilMs != 0) _noteUntilMs += away;
                _hiddenAtMs = 0;
            }
            if (_noteUntilMs != 0 && now >= _noteUntilMs) { _message = null; _noteUntilMs = 0; }
            if (_following && !ShareFollow.IsCurrent(_followToken)) Superseded();
            if (_following && now >= _nextPollMs) Poll(now);
            Layout(now);

            Vector2 mouse = _root.GetViewport().GetMousePosition();
            Target over = _over = Hit(mouse);
            if (_run != null) Th.Stylebox(_run.Btn, "panel", FaceStyle(Target.Run, over, mouseDown));
            Th.Stylebox(_fight.Btn, "panel", FaceStyle(Target.Fight, over, mouseDown));
            ShowTip(over == Target.Run ? _run : over == Target.Fight ? _fight : null);
            var lit = Design.Lit;
            if (_get.SelfModulate != (over == Target.GetApp ? lit : Colors.White)) _get.SelfModulate = over == Target.GetApp ? lit : Colors.White;

            if (mouseDown && !_downLast) _armed = over;
            else if (!mouseDown && _downLast)
            {
                if (_armed != Target.None && _armed == over) Press(_armed);
                _armed = Target.None;
            }
            _downLast = mouseDown;
        }
        catch (Exception ex) { ErrorLog.Once("share button", ex); }
    }

    private StyleBoxFlat FaceStyle(Target face, Target over, bool mouseDown) =>
        over != face ? _sIdle : mouseDown && _armed == face ? _sPressed : _sHover;

    // True while a button (or the panel) is on screen under `p`: the mod keeps the game's own buttons from
    // reacting to that press.
    public bool Covers(Vector2 p)
    {
        if (!IsValid() || !_layer.Visible) return false;
        return (_run?.Covers(p) ?? false) || _fight.Covers(p) || (_msg.Visible && _msg.GetGlobalRect().HasPoint(p));
    }

    private Target Hit(Vector2 p)
    {
        if (_msg.Visible)
        {
            if (_get.Visible && _get.GetGlobalRect().HasPoint(p)) return Target.GetApp;
            if (_close.Visible && _close.GetGlobalRect().Grow(6f).HasPoint(p)) return Target.Close;
        }
        if (_run != null && _run.Covers(p)) return Target.Run;
        return _fight.Covers(p) ? Target.Fight : Target.None;
    }

    private void Press(Target t)
    {
        switch (t)
        {
            case Target.Run: ShareRun(); break;
            case Target.Fight: ShareFight(); break;
            case Target.GetApp: OS.ShellOpen(ShareAction.DownloadUrl); break;
            case Target.Close: _message = null; StopFollowing(); break;
        }
    }

    private void ShareFight()
    {
        if (_fightIndex is not int index) return;
        _following = false;
        _followToken = ShareFollow.Begin();   // this press ends any other button's follow
        var status = ShareAction.ReadStatusFile(AppStatus.FilePath(), DateTimeOffset.UtcNow);
        var action = ShareAction.ForFight(status, _runId, index, _fightFloor);
        GD.Print($"[STS2 Damage] share fight {_runId} #{index}: Spire Sync {status.State}, fights {(status.CanShareFight ? "supported" : "not supported")}");
        if (action.Kind != ShareKind.Share)
        {
            Show(action.Message, action.ShowGetApp, transient: false);
            return;
        }
        // The press time is taken before handing over the fight, so the app's stamp can't predate it.
        var pressedAt = DateTimeOffset.UtcNow;
        ulong pressedAtMs = Time.GetTicksMsec();
        var err = OS.ShellOpen(action.AppLink!);
        if (err != Error.Ok)
        {
            GD.PrintErr($"[STS2 Damage] share fight: opening Spire Sync failed ({err})");
            Show(ShareAction.OpenFailedText, getApp: false, transient: false);
            return;
        }
        // Nothing is copied yet: the fight's page exists only once the server has the fight (Poll copies it).
        Show(action.Message, getApp: false, transient: false);
        _following = true;
        _followFight = true;
        _followIndex = index;
        _followLink = action.WebLink;
        _pressedAt = pressedAt;
        _pressedAtMs = pressedAtMs;
        _hiddenAtMs = 0;
        _nextPollMs = Time.GetTicksMsec() + PollMs;
    }

    private void ShareRun()
    {
        _following = false;
        _followToken = ShareFollow.Begin();   // this press ends any other button's follow
        var status = ShareAction.ReadStatusFile(AppStatus.FilePath(), DateTimeOffset.UtcNow);
        var action = ShareAction.For(status, _runId);
        GD.Print($"[STS2 Damage] share {_runId}: Spire Sync {status.State}");
        if (action.Kind != ShareKind.Share)
        {
            Show(action.Message, action.ShowGetApp, transient: false);
            return;
        }
        // The press time is taken before handing over the run, so the app's stamp can't predate it.
        long pressedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        ulong pressedAtMs = Time.GetTicksMsec();
        // Copy only once the app has been handed the run: a link to a run that isn't shared would not open.
        var err = OS.ShellOpen(action.AppLink!);
        if (err != Error.Ok)
        {
            GD.PrintErr($"[STS2 Damage] share: opening Spire Sync failed ({err})");
            Show(ShareAction.OpenFailedText, getApp: false, transient: false);
            return;
        }
        DisplayServer.ClipboardSet(action.WebLink!);
        // Keep the note up and follow the app's progress for this run (Poll).
        Show(action.Message, getApp: false, transient: false);
        _following = true;
        _followFight = false;
        _shareReported = false;
        _pressedAtUnix = pressedAtUnix;
        _pressedAtMs = pressedAtMs;
        _hiddenAtMs = 0;
        _nextPollMs = Time.GetTicksMsec() + PollMs;
    }

    // Once a second while following: re-read the status file and update the note. Never throws; a failure stops
    // following and leaves the note as it was.
    private void Poll(ulong now)
    {
        _nextPollMs = now + PollMs;
        try
        {
            var status = ShareAction.ReadStatusFile(AppStatus.FilePath(), DateTimeOffset.UtcNow);
            double elapsed = (now - _pressedAtMs) / 1000.0;
            ShareAction.Progress p;
            if (_followFight) p = ShareAction.FollowFight(status, _runId, _followIndex, _pressedAt, elapsed);
            else
            {
                _shareReported |= status.ShareReported;
                p = ShareAction.Follow(status.Share, _shareReported, _runId, _pressedAtUnix, elapsed);
            }
            if (!ShareFollow.IsCurrent(_followToken)) { Superseded(); return; }   // a newer press owns the clipboard
            if (p.Copy && _followLink != null) DisplayServer.ClipboardSet(_followLink);
            if (!ReferenceEquals(p.Message, _message) || p.Done)
            {
                if (p.Done)
                    GD.Print($"[STS2 Damage] share {_runId}{(_followFight ? $" fight #{_followIndex}" : "")}: " +
                             $"{(status.Share?.RunId == _runId ? status.Share.State.ToString() : "no confirmation")}");
                Show(p.Message, getApp: false, transient: p.AutoHide);
            }
            if (p.Done) StopFollowing();
        }
        catch (Exception ex) { StopFollowing(); ErrorLog.Once("share progress", ex); }
    }

    private void StopFollowing()
    {
        _following = false;
        ShareFollow.Cancel(_followToken);
    }

    // Another press (on this button or the other one) took over: stop without copying, and drop this note.
    private void Superseded()
    {
        _following = false;
        _message = null;
        _noteUntilMs = 0;
    }

    private void Show(string text, bool getApp, bool transient)
    {
        _message = text;
        _showGetApp = getApp;
        _closable = !transient;
        _noteUntilMs = transient ? Time.GetTicksMsec() + (ulong)(NoteSeconds * 1000) : 0;
    }

    // ----- The screen's controls -----

    // Once per screen (allocates: node paths): finds the row buttons and the content to stay off, and reads
    // each button's resting rect (ReadRest). Until the row is frozen (RowFreeze), Layout re-reads the buttons
    // whose rect isn't real yet; after that nothing is re-read, so the row (and the Share button) never moves
    // when a button shows or hides.
    private void Bind(Node screen)
    {
        _screen = null;
        Array.Clear(_anchors);
        Array.Clear(_restOk);
        try
        {
            if (screen is not Control sc) return;
            _screen = sc;
            for (int i = 0; i < AnchorNames.Length; i++)
            {
                if (sc.GetNodeOrNull(AnchorNames[i]) is not Control c) continue;
                _anchors[i] = c;
                ReadRest(i, c);
            }
            int found = 0;
            foreach (var a in _anchors) if (a != null) found++;
            if (found == 0) ErrorLog.NoteOnce("share: game-over buttons not found (game changed?): Share button sits bottom-centre right");
        }
        catch (Exception ex) { ErrorLog.Once("share bind", ex); }
    }

    // A button's resting rect: the game's own `_showPosition` (its buttons slide in and out and grow on hover,
    // so the live rect moves) with its size. Without that field, or while it is zero, its position now, and the
    // rect isn't counted as real (`_restOk`). Allocates one boxed read; only until the row is frozen.
    private void ReadRest(int i, Control c)
    {
        _rest[i] = c.Position;
        _restSize[i] = c.Size;
        bool shown = false;
        try
        {
            var t = c.GetType();
            if (!_showField.TryGetValue(t, out var f)) _showField[t] = f = AccessTools.Field(t, "_showPosition");
            if (f != null && f.GetValue(c) is Vector2 v && v != Vector2.Zero) { _rest[i] = v; shown = true; }
        }
        catch { }
        _restOk[i] = shown && _restSize[i].X > 0f && _restSize[i].Y > 0f;
    }

    // Before the freeze: re-read the buttons without a real rect yet. True when every found button has one.
    private bool RefreshRests()
    {
        bool all = true;
        for (int i = 0; i < _anchors.Length; i++)
        {
            var c = _anchors[i];
            if (c == null || !GodotObject.IsInstanceValid(c) || _restOk[i]) continue;
            ReadRest(i, c);
            all &= _restOk[i];
        }
        return all;
    }

    // The game's button row in viewport pixels: the union of every row button's resting rect, visible or not
    // (ShareLayout.Row). Empty when none was found (ShareLayout then uses Continue's spot from the scene).
    private Box RestRow(Transform2D xf)
    {
        for (int i = 0; i < _anchors.Length; i++)
        {
            var c = _anchors[i];
            if (c == null || !GodotObject.IsInstanceValid(c)) { _restBoxes[i] = default; continue; }
            Vector2 o = xf * _rest[i];
            Vector2 s = _restSize[i] * xf.Scale;
            _restBoxes[i] = new Box(o.X, o.Y, s.X, s.Y);
        }
        return ShareLayout.Row(_restBoxes);
    }

    // The screen's transform, which the shake doesn't move: the buttons sit in Ui, and the content in
    // ScreenshakeContainer's other children, both of which fill the screen at offset 0.
    private bool ScreenTransform(out Transform2D xf)
    {
        xf = Transform2D.Identity;
        if (_screen == null || !GodotObject.IsInstanceValid(_screen)) return false;
        xf = _screen.GetGlobalTransformWithCanvas();
        return true;
    }

    // ----- Layout and style -----

    private void Layout(ulong now)
    {
        Vector2 vp;
        try { vp = _root.GetViewportRect().Size; } catch { vp = new Vector2(1920, 1080); }
        float sc = UiTheme.Scale(vp);
        float pad = 12f * sc;

        // The square's side: ButtonH on the game-over screen, the summary's Share box in the Summary spot.
        float side = _spot0 == ShareSpot.GameOver ? ShareLayout.ButtonH * sc : _slot.H;
        if (side > 0f && (sc != _styledScale || side != _styledSide)) { StyleButton(sc, side); _styledScale = sc; _styledSide = side; }

        Box row = default, buttons;
        if (_spot0 == ShareSpot.GameOver)
        {
            if (!LayoutGameOver(now, vp, sc, out row, out buttons)) return;
        }
        else
        {
            // In the summary panel's title row, part of it; nothing without a fight or a panel to sit in.
            if (_fightIndex == null || _anchor.IsEmpty || _slot.IsEmpty) { _fight.Hide(); if (_msg.Visible) _msg.Visible = false; return; }
            buttons = _slot;
            Place(_fight, buttons, now);
        }

        bool showMsg = _message != null;
        if (_msg.Visible != showMsg) _msg.Visible = showMsg;
        if (!showMsg) return;

        bool summary = _spot0 != ShareSpot.GameOver;
        int fsMax = (int)Math.Round(20 * sc);
        int fsMin = Math.Min(fsMax, Design.Type.Small);
        // In the Summary spot the panel sits inside the summary's frame, below its title row (the Share square and the
        // close button), so it is no wider than the frame allows; short of room, its font shrinks (never below
        // Type.Small) rather than covering the title row.
        float mw = summary ? Math.Min(420f * sc, Math.Max(0f, _anchor.W - 2f * pad)) : 420f * sc;
        float minTop = summary ? _slot.Bottom + pad : 0f;
        float room = summary ? _anchor.Bottom - pad - minTop : float.PositiveInfinity;
        var fitKey = (sc, _message, summary ? _anchor : default, summary ? _slot : default);
        bool refit = fitKey != _msgFitKey;
        if (!ReferenceEquals(_msgStyledFor, _message)) { Th.Text(_msgText, _message!); _msgStyledFor = _message; _msgFs = 0; }
        float textW = 0f, textH = 0f;
        // Styles the message at font size f, wraps it and returns the panel's height.
        float HeightAt(int f)
        {
            if (sc != _msgStyledScale || f != _msgFs)
            {
                if (sc != _msgStyledScale) { PanelFrame.Apply(_msg, sc); PanelFrame.Apply(_get, sc); _msgStyledScale = sc; }
                UiTheme.Apply(_msgText, f, UiTheme.Cream);
                UiTheme.Apply(_getLabel, f, UiTheme.Gold);
                UiTheme.Apply(_close, f, _closeLit ? UiTheme.Cream : UiTheme.Gray);
                _msgFs = f;
            }
            float closeW0 = _closable ? f + pad : 0f;
            textW = mw - 2 * pad - closeW0;
            // Width first: the wrapped line count depends on it. Sizes are only written when they change.
            if (_msgText.Size.X != textW) _msgText.Size = new Vector2(textW, _msgText.Size.Y);
            textH = Math.Max(1, _msgText.GetLineCount()) * _msgText.GetLineHeight();
            return ShareLayout.MessageH(textH, pad, _showGetApp ? 42f * sc : 0f);
        }
        int fs = refit || _msgFs <= 0 ? ShareLayout.FitFont(room, fsMax, fsMin, HeightAt) : _msgFs;
        float mh = HeightAt(fs);   // no restyle when FitFont ended on fs
        _msgFitKey = fitKey;
        bool closeLit = _over == Target.Close;
        if (closeLit != _closeLit)
        {
            UiTheme.Apply(_close, fs, closeLit ? UiTheme.Cream : UiTheme.Gray);
            _closeLit = closeLit;
        }

        var textSize = new Vector2(textW, textH);
        if (_msgText.Size != textSize) _msgText.Size = textSize;
        if (_msgText.Position != new Vector2(pad, pad)) _msgText.Position = new Vector2(pad, pad);

        if (_close.Visible != _closable) _close.Visible = _closable;
        var closePos = new Vector2(mw - pad - fs, pad * 0.5f);
        if (_closable && _close.Position != closePos) _close.Position = closePos;

        if (_get.Visible != _showGetApp) _get.Visible = _showGetApp;
        if (_showGetApp)
        {
            var getSize = new Vector2(190f * sc, 42f * sc);
            var getPos = new Vector2(pad, pad + textH + pad);
            if (_get.Position != getPos) _get.Position = getPos;
            if (_get.Size != getSize) _get.Size = getSize;
            if (_getLabel.Size != getSize) _getLabel.Size = getSize;
        }
        var msgSize = new Vector2(mw, mh);
        if (_msg.Size != msgSize) _msg.Size = msgSize;
        // Game-over: above the buttons, never over them or the game's buttons where avoidable (PlacePanel).
        // Summary: inside the bottom of the summary panel, below its title row (ShareLayout.InPanel), clear of the
        // rewards and Proceed.
        var panel = summary
            ? ShareLayout.InPanel(_anchor, mw, mh, pad, minTop)
            : ShareLayout.PlacePanel(buttons, row, mw, mh, vp.X, vp.Y, sc);
        var msgPos = new Vector2(panel.X, panel.Y);
        if (_msg.Position != msgPos) _msg.Position = msgPos;
    }

    // The game-over screen: Share run beside the game's row, Share fight (when set) beside Share run. False while
    // the row isn't frozen yet (nothing shown). `buttons`: the union of the buttons shown, for the panel.
    private bool LayoutGameOver(ulong now, Vector2 vp, float sc, out Box row, out Box buttons)
    {
        row = buttons = default;
        bool haveScreen = ScreenTransform(out var screen);
        if (haveScreen && !_freeze.Frozen)
        {
            bool complete = RefreshRests();
            Vector2 s = screen.Scale;
            _freeze.Step(complete, screen.Origin.X, screen.Origin.Y, s.X, s.Y, now - _boundAtMs);
        }
        else if (!haveScreen && !_freeze.Frozen && now - _boundAtMs >= RowFreeze.MaxWaitMs)
            _freeze.Step(true, 0f, 0f, 1f, 1f, RowFreeze.MaxWaitMs);   // no screen to read: the scene default
        if (!_freeze.Frozen)
        {
            // Not placed yet: hidden, and the first-appearance glow waits for it.
            _run!.Hide();
            _fight.Hide();
            if (_msg.Visible) _msg.Visible = false;
            return false;
        }
        if (haveScreen)
        {
            // Recomputed only on a new screen, a resize, a UI-scale change or a real move of the screen (its
            // transform excludes the shake), never on a button showing or hiding.
            if (!_rowValid || vp != _rowVp || sc != _rowScale || screen != _rowXf)
            {
                _row = RestRow(screen);
                _rowValid = true; _rowVp = vp; _rowScale = sc; _rowXf = screen;
            }
        }
        row = _row;
        // Fixed spots (ShareLayout.Pair): Share run beside the row, Share fight under it, on every page.
        var (runAt, fightAt) = ShareLayout.Pair(row, vp.X, vp.Y, sc);
        Place(_run!, runAt, now);
        buttons = runAt;
        if (_fightIndex != null)
        {
            Place(_fight, fightAt, now);
            buttons = buttons.Union(fightAt);
        }
        else _fight.Hide();
        return true;
    }

    // Shows `f` at `at`: the gold square, its glyph centred, and the first-appearance glow.
    private static void Place(Face f, Box at, ulong now)
    {
        if (!f.Btn.Visible) f.Btn.Visible = true;
        if (f.ShownAtMs == 0) f.ShownAtMs = now;
        f.At = at;
        var btnPos = new Vector2(at.X, at.Y);
        var btnSize = new Vector2(at.W, at.H);
        if (f.Btn.Position != btnPos) f.Btn.Position = btnPos;
        if (f.Btn.Size != btnSize) f.Btn.Size = btnSize;
        var (ix, iy, iside) = ShareLayout.GlyphBox(at.W, at.H);
        bool iconOn = iside > 0f;
        if (f.Icon.Visible != iconOn) f.Icon.Visible = iconOn;
        var iconPos = new Vector2(ix, iy);
        var iconSize = new Vector2(iside, iside);
        if (f.Icon.Position != iconPos) f.Icon.Position = iconPos;
        if (f.Icon.Size != iconSize) f.Icon.Size = iconSize;   // a resize redraws the glyph

        // The first-appearance glow: a gold halo that pulses, fades, then hides for good on this screen.
        float glow = ShareLayout.Glow(now - f.ShownAtMs);
        bool glowOn = glow > 0.001f;
        if (f.Glow.Visible != glowOn) f.Glow.Visible = glowOn;
        if (glowOn)
        {
            if (f.Glow.Position != btnPos) f.Glow.Position = btnPos;
            if (f.Glow.Size != btnSize) f.Glow.Size = btnSize;
            var m = Design.Alpha(Colors.White, glow);
            if (f.Glow.Modulate != m) f.Glow.Modulate = m;
        }
    }

    // On a scale or size change only: the gold face in three states and the halo, proportioned to the square.
    private void StyleButton(float sc, float side)
    {
        try
        {
            int radius = (int)Math.Round(side * 0.18f);
            int border = Math.Max(1, (int)Math.Round(side / 30f));
            Paint(_sIdle, FaceIdle, Rim, radius, border, side);
            Paint(_sHover, FaceHover, RimHover, radius, border, side);
            Paint(_sPressed, FacePressed, Rim, radius, border, side);
            _sGlow.SetCornerRadiusAll(radius);
            _sGlow.ShadowColor = new Color(UiTheme.BrandGold, 0.85f);
            _sGlow.ShadowSize = Math.Max(1, (int)Math.Round(side * 0.3f));
            _run?.Icon.QueueRedraw();
            _fight.Icon.QueueRedraw();
        }
        catch (Exception ex) { ErrorLog.Once("share style", ex); }
    }

    // The hover label for the face under the mouse (null: none): its name in a small frame by the button.
    private void ShowTip(Face? f)
    {
        bool on = f != null && f.Btn.Visible && !f.At.IsEmpty;
        if (_tip.Visible != on) _tip.Visible = on;
        if (!on) return;
        Vector2 vp;
        try { vp = _root.GetViewportRect().Size; } catch { vp = new Vector2(1920, 1080); }
        float sc = UiTheme.Scale(vp);
        int fs = Math.Max(Design.Type.Small, (int)Math.Round(20 * sc));
        if (sc != _tipStyledScale) { PanelFrame.Apply(_tip, sc); UiTheme.Apply(_tipText, fs, UiTheme.Cream); _tipStyledScale = sc; _tipFor = null; }
        if (!ReferenceEquals(_tipFor, f!.Text)) { Th.Text(_tipText, f.Text); _tipFor = f.Text; }
        var font = _tipText.GetThemeFont("font");
        float textW = font != null ? font.GetStringSize(f.Text, HorizontalAlignment.Left, -1f, fs).X : fs * 0.55f * f.Text.Length;
        float pad = 10f * sc;
        var size = new Vector2((float)Math.Ceiling(textW + 2f * pad), (float)Math.Ceiling(fs * 1.4f + pad));
        Box others = default;
        if (_run != null && _run.Btn.Visible) others = others.Union(_run.At);
        if (_fight.Btn.Visible) others = others.Union(_fight.At);
        if (_spot0 == ShareSpot.Summary) others = others.Union(_avoid);
        var at = ShareLayout.PlaceTip(f.At, others, size.X, size.Y, vp.X, vp.Y, sc);
        var pos = new Vector2(at.X, at.Y);
        if (_tip.Size != size) _tip.Size = size;
        if (_tipText.Size != size) _tipText.Size = size;
        if (_tip.Position != pos) _tip.Position = pos;
    }

    // Drawn only when Godot asks (QueueRedraw on a restyle, or a resize): the open-top box, then the arrow.
    private static void DrawIcon(Control icon)
    {
        try
        {
            var g = ShareLayout.ShareGlyph(icon.Size.X);
            if (g.Line <= 0f) return;
            var box = new[]
            {
                new Vector2(g.GapL, g.BoxTop), new Vector2(g.BoxL, g.BoxTop), new Vector2(g.BoxL, g.BoxBottom),
                new Vector2(g.BoxR, g.BoxBottom), new Vector2(g.BoxR, g.BoxTop), new Vector2(g.GapR, g.BoxTop),
            };
            icon.DrawPolyline(box, Ink, g.Line, true);
            icon.DrawLine(new Vector2(g.ShaftX, g.ShaftTop), new Vector2(g.ShaftX, g.ShaftBottom), Ink, g.Line, true);
            var head = new[]
            {
                new Vector2(g.ShaftX - g.HeadDX, g.ShaftTop + g.HeadDY), new Vector2(g.ShaftX, g.ShaftTop),
                new Vector2(g.ShaftX + g.HeadDX, g.ShaftTop + g.HeadDY),
            };
            icon.DrawPolyline(head, Ink, g.Line, true);
        }
        catch (Exception ex) { ErrorLog.Once("share icon", ex); }
    }

    private static void Paint(StyleBoxFlat sb, Color face, Color rim, int radius, int border, float side)
    {
        sb.BgColor = face;
        sb.BorderColor = rim;
        sb.SetBorderWidthAll(border);
        sb.SetCornerRadiusAll(radius);
        sb.ShadowColor = Design.ShareShadow;
        sb.ShadowSize = Math.Max(1, (int)Math.Round(side * 0.1f));
        sb.ShadowOffset = new Vector2(0f, side * 0.05f);
        sb.AntiAliasing = true;
    }
}

// Where a ShareButton lives: the game-over screen (Share run, plus Share fight for the run's last fight), or
// under the end-of-combat summary (Share fight only).
internal enum ShareSpot { GameOver, Summary }
