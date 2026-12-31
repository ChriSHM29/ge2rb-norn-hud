using System.Text.Json.Serialization;

namespace NornOverlayHost;

public sealed class TelemetryState
{
    public HuntReport? Report { get; set; }
    public string BuildStyle { get; set; } = "melee";
    public string DetectionSource { get; set; } = "standby";
    public int StorageVersion { get; set; }
    public int Confidence { get; set; }
    public bool GameRunning { get; set; }
    public int? GamePid { get; set; }
    public bool Pinned { get; set; }
    public bool HpBarMoveMode { get; set; }
    public int[]? GameRect { get; set; }
    public string Blade { get; set; } = "Short Blade";
    public string Gun { get; set; } = "Sniper";
    public bool AutoEquip { get; set; } = true;
    public bool AutoCombatMode { get; set; } = true;
    public bool ShowSmallEnemies { get; set; }
    public string StateMode { get; set; } = "Normal";
    public string UiStyle { get; set; } = "ghost";
    public double UiScale { get; set; } = 1.0;
    /// <summary>UiScale within its limits; the slider in ⚙ LOOK uses the same ones.</summary>
    public double Scale => Math.Clamp(UiScale > 0 ? UiScale : 1.0, 0.80, 2.00);
    public double PrepWidth { get; set; } = 436;
    public double CombatWidth { get; set; } = 340;
    public double HpBarWidth { get; set; } = 404;
    public double Opacity { get; set; } = 0.92;
    public bool Compact { get; set; }
    public bool DpsEnabled { get; set; } = true;
    public bool DpsOnly { get; set; }
    public bool ShowHpBar { get; set; } = true;
    public bool CombatAlerts { get; set; } = true;
    public bool ShowPlanner { get; set; } = true;
    public bool CraftAlerts { get; set; } = true;
    public bool ShowBuilds { get; set; } = true;
    public bool ShowHunts { get; set; } = true;
    public bool CombatLog { get; set; }
    public string CombatLogFolder { get; set; } = "";
    public bool OnlyOverGame { get; set; }
    public bool Welcomed { get; set; } = true;
    public bool CheckUpdates { get; set; }
    public string UpdateSkipped { get; set; } = "";
    public Dictionary<string, string> Hotkeys { get; set; } = new();
    public string StatusText { get; set; } = "Connecting to NORN Bridge...";
    public EquippedInfo? Equipped { get; set; }
    public FieldState? Field { get; set; }
    public CombatDps? Combat { get; set; }
    public BriefingData? Briefing { get; set; }
    public string PrepTab { get; set; } = "mission";
    public CraftPlan? Planner { get; set; }
    public CraftAlert? PlannerAlert { get; set; }
    public GoalsInfo Goals { get; set; } = new();
    public HuntResult? LastHunt { get; set; }
}

public sealed class HuntResult
{
    public int Seq { get; set; }
    public int Id { get; set; }
    public int? VsBest { get; set; }
    public bool Best { get; set; }
}

// What the last hunt brought, until it is closed or another mission is accepted. See hunt_report.py
public sealed class HuntReport
{
    public string Mission { get; set; } = "";
    public int Rank { get; set; }
    public HuntRecord? Result { get; set; } // null without the DPS meter
    public bool Waiting { get; set; } // the rewards are not in the storage yet
    public bool Helps { get; set; } // the mission can give something the goals need
    public List<HuntGain> Gains { get; set; } = new();
    public int Materials { get; set; }
    public int Arcs { get; set; }
    public List<SkillInstall> Skills { get; set; } = new();
}

public sealed class HuntGain
{
    public string Name { get; set; } = "";
    public int N { get; set; }
    public List<string> Goals { get; set; } = new();
    public GainReady? Ready { get; set; }
}

public sealed class GainReady
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int GoalId { get; set; }
    public bool Trades { get; set; }
}

public sealed class HuntsResponse
{
    public int Total { get; set; }
    public List<HuntRecord> Hunts { get; set; } = new();
    public HuntRecord? Open { get; set; }
    public List<HuntWeapon> Weapons { get; set; } = new();
}

/// <summary>Members, Curve and the rival's curve only come with the open one.</summary>
public sealed class HuntRecord
{
    public int Id { get; set; }
    public long At { get; set; }
    public string Mission { get; set; } = "";
    public int Rank { get; set; }
    public string Blade { get; set; } = "";
    public string BladeName { get; set; } = "";
    public List<string> BladeElements { get; set; } = new();
    public string GunName { get; set; } = "";
    public double ElapsedSec { get; set; }
    public double Dps { get; set; }
    public bool Counts { get; set; }
    public double RivalDps { get; set; }
    public int? VsBest { get; set; }
    public bool Best { get; set; }
    public long Other { get; set; } // poison
    public long Rest { get; set; } // damage that your game did not know who took
    public bool Guest { get; set; }
    public List<DpsMember> Members { get; set; } = new();
    public List<long> Curve { get; set; } = new();
    public List<long> RivalCurve { get; set; } = new();
    public double RivalSec { get; set; }
}

public sealed class HuntWeapon
{
    public string Blade { get; set; } = "";
    public int Hunts { get; set; }
    public double Average { get; set; }
    public double Best { get; set; }
}

public sealed class GoalsInfo
{
    public List<GearGoal> Gear { get; set; } = new();
    public List<SkillGoal> Skills { get; set; } = new();
    public bool Synced { get; set; }
    public List<CraftNow> Now { get; set; } = new();
    public List<NextHunt> Hunts { get; set; } = new();
    public int TopRank { get; set; } // highest mission rank played, 0 when it is not known
    public List<string> Skipped { get; set; } = new(); // missions the player does not want suggested
    public int Count => Gear.Count + Skills.Count;
}

// A craft possible today for a goal, see next_steps.py
public sealed class CraftNow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int GoalId { get; set; }
    public string Goal { get; set; } = "";
    public List<Trade> Trades { get; set; } = new(); // to do first; none when every material is there
    public List<SharedMaterial> Shared { get; set; } = new();
}

public sealed class Trade
{
    public string Get { get; set; } = "";
    public List<TradeCost> Cost { get; set; } = new();
}

public sealed class TradeCost
{
    public string Name { get; set; } = "";
    public int N { get; set; }
}

// A trade spends it and another goal could use it
public sealed class SharedMaterial
{
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";
}

public sealed class NextHunt
{
    public string MissionId { get; set; } = "";
    public string Name { get; set; } = "";
    public int Rank { get; set; }
    public bool Above { get; set; } // over the highest rank played, so it may be locked
    public string Field { get; set; } = "";
    public List<string> Goals { get; set; } = new();
    public List<HuntEnd> Ends { get; set; } = new(); // crafts it gives everything missing for
    public List<HuntGive> Gives { get; set; } = new();
}

public sealed class HuntEnd
{
    public string Goal { get; set; } = "";
    public string Craft { get; set; } = "";
    public bool Final { get; set; }
    public int Rate { get; set; }
}

public sealed class HuntGive
{
    public string Name { get; set; } = "";
    public int Rate { get; set; }
    public List<string> Goals { get; set; } = new();
}

public sealed class GearGoal
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Rank { get; set; }
    public List<string> Elements { get; set; } = new();
    public bool Done { get; set; }
    public int Steps { get; set; }
    public int NextId { get; set; }
    public string NextName { get; set; } = "";
    public CraftLine? Line { get; set; }
    public bool Ready { get; set; }
    public int DoneCount { get; set; }
    public int Total { get; set; }
}

public sealed class SkillGoal
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public int Level { get; set; }
    public int Count { get; set; }
    public string Best { get; set; } = "";
    public SkillArc? Arc { get; set; }
}

public sealed class CraftAlert
{
    public int Seq { get; set; }
    public string Title { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
}

/// <summary>Where a piece comes from: every upgrade from the first one to it.</summary>
public sealed class CraftLine
{
    public List<LinePiece> Pieces { get; set; } = new();
    public int Left { get; set; }
    public bool Fresh { get; set; } // nothing you own leads to it, so its first piece is crafted new
    public List<string> Branch { get; set; } = new(); // what you own that went another way
}

public sealed class LinePiece
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Rank { get; set; }
    public string State { get; set; } = ""; // past, yours, next, todo, or given: a story weapon you do not have
}

public sealed class CraftPlan
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Rank { get; set; }
    public List<string> Elements { get; set; } = new();
    public string Aragami { get; set; } = "";
    public string Image { get; set; } = "";
    public List<double> Focus { get; set; } = new();
    public bool Synced { get; set; }
    public int Owned { get; set; }
    public string? OwnedUpgrade { get; set; }
    public bool Ready { get; set; }
    public int Price { get; set; }
    public CraftBase? Base { get; set; }
    public BuildStep? Final { get; set; } // the piece this one leads to, or itself
    public CraftLine? Line { get; set; }
    public List<CraftMaterial> Materials { get; set; } = new();
    public int DoneCount { get; set; }
    public List<FarmMission> Missions { get; set; } = new();
}

public sealed class CraftBase
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool Owned { get; set; }
    public bool Craftable { get; set; }
}

public sealed class CraftMaterial
{
    public string Name { get; set; } = "";
    public int Need { get; set; }
    public int Have { get; set; }
    public bool Done { get; set; }
    public string Aragami { get; set; } = "";
    public string Image { get; set; } = "";
    public List<double> Focus { get; set; } = new();
    public List<string> Other { get; set; } = new();
}

public sealed class FarmMission
{
    public string MissionId { get; set; } = "";
    public string Name { get; set; } = "";
    public string RankLabel { get; set; } = "";
    public string Field { get; set; } = "";
    public string Aragami { get; set; } = "";
    public string Image { get; set; } = "";
    public List<double> Focus { get; set; } = new();
    public List<FarmDrop> Gives { get; set; } = new();
}

public sealed class FarmDrop
{
    public string Name { get; set; } = "";
    public int Rate { get; set; }
}

public sealed class CraftHit
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Rank { get; set; }
    public List<string> Elements { get; set; } = new();
    public int Owned { get; set; }
    public bool Ready { get; set; }
    public int NextId { get; set; } // first craft on the way to it
}

public sealed class GearSkill
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public List<string> Contains { get; set; } = new();
    public List<string> Lowers { get; set; } = new();
    public int Count { get; set; }
    public Dictionary<string, int> On { get; set; } = new(); // gear type -> how many have it
    public int Level { get; set; }
    public bool Match { get; set; }
}

public class SkillGear
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Rank { get; set; }
    public int Place { get; set; }
    public int PlaceTotal { get; set; }
    public bool Equipped { get; set; }
    public List<string> Elements { get; set; } = new();
    public int Has { get; set; }
    public List<string> Missing { get; set; } = new();
    public List<GearSkill> Skills { get; set; } = new();
    public string Image { get; set; } = "";
    public List<double> Focus { get; set; } = new();
}

public sealed class BuildInfo
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>How the end-game set gets a skill: "own" and "craft" come with a piece, "install" goes on one.</summary>
public sealed class SkillOrigin
{
    public string Kind { get; set; } = "";
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Slot { get; set; } = "";
    public int Steps { get; set; }
    public int NextId { get; set; }
}

// An Abandoned God Arc you own with a skill
public sealed class SkillArc
{
    public int Id { get; set; } // of the skill, when it comes from a search
    public string Name { get; set; } = ""; // the skill it holds: the one wanted or a compound that includes it
    public List<string> Contains { get; set; } = new();
    public List<string> Lowers { get; set; } = new();
    public int Level { get; set; }
    public string Kind { get; set; } = ""; // class of the gear that can take it
    public string Piece { get; set; } = ""; // where to install it, "" when it does not fit the set
    public string Over { get; set; } = ""; // skill it replaces, "" for a free slot
    public string Worn { get; set; } = "";
    public int Count { get; set; }
    public string List { get; set; } = ""; // list of the game's Install Skill menu and place in it, By Acquisition
    public int Place { get; set; }
    public int PlaceTotal { get; set; }
    public string WantedFor { get; set; } = ""; // it is the only one of its level and the end-game set wants it for this piece
    public int WantedRank { get; set; }
    public string UsedOn { get; set; } = ""; // the same, seen from the end-game set: the piece where the set you wear uses it
}

public sealed class BuildSkill
{
    public SkillArc? Arc { get; set; }
    public int Id { get; set; }
    public SkillOrigin? Source { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public int Now { get; set; }
    public int Goal { get; set; }
    public int Final { get; set; }
}

public sealed class BuildHelp
{
    public string Name { get; set; } = "";
    public int Level { get; set; }
}

public sealed class BuildPart
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Rank { get; set; }
    public int Place { get; set; }
    public int PlaceTotal { get; set; }
    public bool Equipped { get; set; }
    public List<string> Elements { get; set; } = new();
    public List<GearSkill> Skills { get; set; } = new();
    public List<BuildHelp> Helps { get; set; } = new();
    public string Aragami { get; set; } = "";
    public string Image { get; set; } = "";
    public List<double> Focus { get; set; } = new();
    public CraftPlan? Plan { get; set; }
}

public sealed class BuildSlot
{
    public string Slot { get; set; } = "";
    public BuildPart? Now { get; set; }
    public BuildPart? Goal { get; set; }
}

public sealed class BuildStep
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>Upgrade of a piece you own, almost as good as the best one and with fewer crafts.</summary>
public sealed class CloserPart
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string From { get; set; } = "";
    public int Steps { get; set; }
    public int NextId { get; set; }
}

public sealed class FinalSlot
{
    public string Slot { get; set; } = "";
    public BuildPart? Part { get; set; }
    public CraftLine? Line { get; set; }
    public CloserPart? Closer { get; set; }
    public List<BuildStep> Steps { get; set; } = new(); // what is left to craft, in order; empty once it is yours
}

public sealed class FinalBuild
{
    public List<FinalSlot> Slots { get; set; } = new();
    public int Owned { get; set; }
    public int Total { get; set; }
    public List<SkillInstall> Installs { get; set; } = new();
}

public sealed class SkillInstall
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public List<string> Contains { get; set; } = new();
    public List<string> Lowers { get; set; } = new();
    public string Slot { get; set; } = "";
    public string Replaces { get; set; } = "";
    public bool OnGear { get; set; }
    public SkillArc? Arc { get; set; }
    public int SkillId { get; set; } // key skill it is for
    public List<BuildHelp> Adds { get; set; } = new(); // levels it adds to the key skills, or takes away
    public bool Extra { get; set; } // fills a slot that the key skills leave free
    public bool Done { get; set; }
}

public sealed class BuildResponse
{
    public FinalBuild? Final { get; set; }
    public List<BuildInfo> Builds { get; set; } = new();
    public string Build { get; set; } = "";
    public string Blade { get; set; } = "";
    public string Gun { get; set; } = "";
    public List<BuildSkill> Skills { get; set; } = new();
    public List<BuildSlot> Slots { get; set; } = new();
    public List<SkillInstall> Installs { get; set; } = new(); // to do now, the most useful first
    public bool Synced { get; set; }
}

public sealed class SkillSource
{
    public int Id { get; set; }
    public CraftLine? Line { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Rank { get; set; }
    public List<string> Elements { get; set; } = new();
    public int Steps { get; set; }
    public int NextId { get; set; }
    public bool Ready { get; set; }
    public List<BuildHelp> Gives { get; set; } = new();
}

public sealed class GearSkillResponse
{
    public List<GearSkill> Others { get; set; } = new(); // match the text but are on none of your God Arcs
    public List<SkillSource> Craft { get; set; } = new();
    public List<SkillArc> Arcs { get; set; } = new();
    public List<GearSkill> Wanted { get; set; } = new();
    public List<GearSkill> Skills { get; set; } = new();
    public List<SkillGear> Gear { get; set; } = new();
    public int GearTotal { get; set; }
    public bool Synced { get; set; }
}

public sealed class CraftSearchResponse
{
    public List<CraftHit> Results { get; set; } = new();
}

public sealed class EquippedInfo
{
    public bool Synced { get; set; }
    public string BladeName { get; set; } = "";
    public string GunName { get; set; } = "";
    public string ShieldName { get; set; } = "";
}

public sealed class LiveBond
{
    public int Idx { get; set; }
    public string Label { get; set; } = "";
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public double Pct { get; set; }
    public bool Broken { get; set; }
}

public sealed class LiveStatus
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public double Sec { get; set; }
    public double Pct { get; set; }
}

public sealed class LiveEnemy
{
    public int Uid { get; set; }
    public long Ptr { get; set; }
    public string Name { get; set; } = "";
    public string Size { get; set; } = "Medium";
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public double HpPct { get; set; }
    public bool Alive { get; set; }
    public bool LowHp { get; set; }
    public bool Enraged { get; set; }
    public List<LiveBond> Bonds { get; set; } = new();
    public List<LiveStatus> Statuses { get; set; } = new();
}

public sealed class FieldState
{
    public bool InField { get; set; }
    public int SurvivalPhase { get; set; }
    public int SurvivalTotal { get; set; }
    public List<LiveEnemy> Enemies { get; set; } = new();
}

public sealed class DpsMember
{
    public int Slot { get; set; }
    public string Name { get; set; } = "";
    public bool IsLocal { get; set; }
    public string Color { get; set; } = "#E63946";
    public long TotalDamage { get; set; }
    public long BladeDamage { get; set; }
    public long PoisonDamage { get; set; } // of the poison that a hit of this player put
    public long GunDamage { get; set; } // the game does not tell the weapon of every hit
    public double SharePct { get; set; }
    public double Dps { get; set; }
    public double BurstDps { get; set; } // of the last 10 seconds, 0 out of combat
    public int Hits { get; set; }
    public double? CritRatePct { get; set; } // null if it is not known of every hit
    public bool WeaponKnown { get; set; } = true; // the game does not tell the weapon of every hit
    public bool Known { get; set; } = true; // false for the others when you are a guest
    public long MaxHit { get; set; }
}

public sealed class CombatDps
{
    public string Status { get; set; } = "idle";
    public string Detail { get; set; } = "";
    public bool InCombat { get; set; }
    public bool IsLastHunt { get; set; }
    public string LastHuntMission { get; set; } = "";
    public double ElapsedSec { get; set; }
    public long TotalDamage { get; set; }
    public long OtherDamage { get; set; } // of the total, poison
    public long RestDamage { get; set; } // of the total, what this game does not know who took
    public bool Guest { get; set; }
    public double PartyDps { get; set; }
    public List<DpsMember> Members { get; set; } = new();
}

public sealed class BriefingData
{
    public BriefingMission? Mission { get; set; }
    public WhatToTake? Take { get; set; }
    public List<ResistedAlert> ResistedAlerts { get; set; } = new();
    public List<ElementScore> BestElements { get; set; } = new();
    public List<IncomingThreat> Incoming { get; set; } = new();
    public List<PhysicalCount> PhysicalTypes { get; set; } = new();
    public RecommendedArt? RecommendedArt { get; set; }
    public List<BriefingTarget> Targets { get; set; } = new();
    public int HiddenSmallCount { get; set; }
    public int DefeatedCount { get; set; }
    public bool AllDefeatedInField { get; set; }
    public int TotalTargets { get; set; }
}

public sealed class BriefingMission
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Name { get; set; } = "";
    public string RankLabel { get; set; } = "R--";
    public string Category { get; set; } = "";
    public string Field { get; set; } = "";
    public bool IsSurvival { get; set; }
    public int SurvivalPhase { get; set; }
    public int SurvivalTotal { get; set; }
}

// What to take from your weapons, see mission_gear.py
public sealed class WhatToTake
{
    public TakePick? Blade { get; set; }
    public TakePick? Gun { get; set; }
    public int Targets { get; set; }
    public List<string> Immune { get; set; } = new(); // targets no blade hurts
}

public sealed class TakePick
{
    public TakeWeapon Best { get; set; } = new();
    public TakeWeapon? Worn { get; set; } // what you wear, when it is another one
    public TakeWeapon? Near { get; set; } // nearly as good
    public TakeWeapon? Trap { get; set; } // more attack, but worse here
}

public sealed class TakeWeapon
{
    public string Name { get; set; } = "";
    public bool Equipped { get; set; }
    public int Attack { get; set; }
    public string Type { get; set; } = "";
    public List<string> Elements { get; set; } = new();
    public int Weak { get; set; }
    public int Resist { get; set; }
    public int Damage { get; set; } // what a hit deals here, to compare
}

public sealed class ResistedAlert
{
    public string Element { get; set; } = "";
    public List<string> Slots { get; set; } = new();
    public List<string> ResistedBy { get; set; } = new();
}

public sealed class ElementScore
{
    public string Element { get; set; } = "";
    public int Weak { get; set; }
    public int Resist { get; set; }
}

public sealed class IncomingThreat
{
    public string Element { get; set; } = "";
    public int Count { get; set; }
}

public sealed class PhysicalCount
{
    public string Type { get; set; } = "";
    public string Label { get; set; } = "";
    public int Count { get; set; }
}

public sealed class RecommendedArt
{
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Unlock { get; set; } = "";
}

public sealed class HitSpot
{
    public string Part { get; set; } = "";
    public string Type { get; set; } = "";
    public int? DmgPct { get; set; }
}

public sealed class BriefingTarget
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Size { get; set; } = "Medium";
    public string InstanceTag { get; set; } = "";
    public bool Enraged { get; set; }
    public string StateUsed { get; set; } = "Normal";
    public bool AutoSwitched { get; set; }
    public List<string> Weaknesses { get; set; } = new();
    public List<HitSpot> BladeHits { get; set; } = new();
    public List<HitSpot> BladeAvoid { get; set; } = new();
    public List<HitSpot> GunHits { get; set; } = new();
    public string Note { get; set; } = "";
    public List<string> Bonds { get; set; } = new();
}

/// <summary>Everything that matches the search box, what you own and need first.</summary>
public sealed class FindResponse
{
    public string Query { get; set; } = "";
    public bool Synced { get; set; }
    public bool Known { get; set; } // whether it has read what you own, now or before the game was closed
    public List<SkillArc> Arcs { get; set; } = new();
    public List<FoundGear> Gear { get; set; } = new();
    public List<GearSkill> Skills { get; set; } = new(); // on none of your God Arcs
    public List<FoundMaterial> Materials { get; set; } = new();
    public int MaterialsYours { get; set; }
    public List<string> Partial { get; set; } = new(); // groups where the text is only the start of longer words
    public List<FoundCraft> Craft { get; set; } = new();
    public List<FoundMission> Missions { get; set; } = new();
    public Dictionary<string, int> Totals { get; set; } = new(); // of each group, also what does not fit in its list
}

public sealed class FoundGear : SkillGear
{
    public bool BySkill { get; set; }
    public string Why { get; set; } = "";
}

public sealed class FoundMaterial
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Have { get; set; }
    public int Need { get; set; } // for every craft on the way to the goals
    public List<string> Goals { get; set; } = new();
    public int Uses { get; set; }
    public List<string> Other { get; set; } = new();
    public List<FoundMission> Missions { get; set; } = new();
}

public sealed class FoundCraft
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Rank { get; set; }
    public int NextId { get; set; }
    public bool Goal { get; set; }
    public bool Ready { get; set; }
    public string Note { get; set; } = "";
}

public sealed class FoundMission
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Rank { get; set; }
    public string Field { get; set; } = "";
    public string Who { get; set; } = ""; // Aragami in it that match
    public int Rate { get; set; }
}

public sealed class WsEnvelope
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("data")]
    public TelemetryState? Data { get; set; }
}
