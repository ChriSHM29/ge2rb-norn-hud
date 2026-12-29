import React, { useEffect, useState } from 'react';
import {
  CheckCircle2,
  Circle,
  MapPin,
  ShieldAlert,
  Sparkles,
  Swords,
  X,
  Layers,
  Package,
  ChevronRight,
  Crosshair,
} from 'lucide-react';
import { Aragami, BloodArt, Mission, Stage } from '../types';
import {
  BLADE_WEAPON_MAP,
  BladeWeapon,
  CATEGORY_STYLE,
  computeMissionLoadout,
  getFlagshipTarget,
  getSalvageTierForRank,
  getWeaponHitGuideForAragami,
  GUN_WEAPON_MAP,
  GunWeapon,
  recommendBloodArtsForMission,
} from '../utils/tactical';
import { ElementBadge, PhysicalBadge } from './TacticalIcons';
import { AragamiPortrait } from './AragamiPortrait';
import { EnemyBanner } from './EnemyBanner';

interface MissionDrawerProps {
  mission: Mission | null;
  aragamiById: Record<string, Aragami>;
  bloodArts: BloodArt[];
  stageById: Record<string, Stage>;
  isCompleted: boolean;
  onToggleComplete: (id: string) => void;
  onSelectAragami: (id: string) => void;
  onSelectStage: (id: string) => void;
  onSelectBloodArt: (art: BloodArt) => void;
  onClose: () => void;
}

export const MissionDrawer: React.FC<MissionDrawerProps> = ({
  mission,
  aragamiById,
  bloodArts,
  stageById,
  isCompleted,
  onToggleComplete,
  onSelectAragami,
  onSelectStage,
  onSelectBloodArt,
  onClose,
}) => {
  const [equippedBlade, setEquippedBlade] = useState<BladeWeapon>(() => {
    try {
      return (localStorage.getItem('ge2rb-blade') as BladeWeapon) || 'All';
    } catch {
      return 'All';
    }
  });
  const [equippedGun, setEquippedGun] = useState<GunWeapon>(() => {
    try {
      return (localStorage.getItem('ge2rb-gun') as GunWeapon) || 'All';
    } catch {
      return 'All';
    }
  });

  const updateBlade = (b: BladeWeapon) => {
    setEquippedBlade(b);
    try {
      localStorage.setItem('ge2rb-blade', b);
    } catch {}
  };

  const updateGun = (g: GunWeapon) => {
    setEquippedGun(g);
    try {
      localStorage.setItem('ge2rb-gun', g);
    } catch {}
  };

  useEffect(() => {
    if (!mission) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [mission, onClose]);

  if (!mission) return null;

  const loadout = computeMissionLoadout(mission, aragamiById);
  const flagship = getFlagshipTarget(mission, aragamiById);
  const recommendedArts = recommendBloodArtsForMission(mission, aragamiById, bloodArts);
  const stage = mission.fieldId ? stageById[mission.fieldId] : undefined;
  const salvageTier = getSalvageTierForRank(stage, mission.rank);
  const uniqueSalvageItems = salvageTier
    ? Array.from(
        new Map(
          salvageTier.nodes.flatMap((n) => n.items.map((it) => [it.id, { ...it, node: n.node }]))
        ).values()
      )
    : [];

  return (
    <div className="fixed inset-0 z-50 flex justify-end bg-black/70 backdrop-blur-xs" onClick={onClose}>
      <aside
        className="relative w-full max-w-2xl h-full overflow-y-auto bg-[#101620] border-l border-[#2B394E] shadow-2xl flex flex-col"
        onClick={(e) => e.stopPropagation()}
        aria-label="Mission Tactical Briefing"
      >
        {/* Top Briefing Header */}
        <div className="sticky top-0 z-20 bg-[#101620]/95 backdrop-blur border-b border-[#263245] px-6 py-4 flex items-start justify-between gap-4">
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2 mb-1.5">
              <span
                className={`text-[11px] font-semibold uppercase tracking-wider px-2 py-0.5 rounded border ${
                  CATEGORY_STYLE[mission.category] || 'bg-slate-700/40 text-slate-300 border-slate-600'
                }`}
              >
                {mission.category}
              </span>
              {mission.rank && (
                <span className="font-mono-num text-xs font-bold px-2 py-0.5 rounded bg-[#E63946]/18 text-[#FF7A85] border border-[#E63946]/50">
                  RANK {String(mission.rank).padStart(2, '0')}
                </span>
              )}
              {mission.isStory && (
                <span className="text-[11px] font-semibold px-2 py-0.5 rounded bg-[#F2B705]/18 text-[#FCD34D] border border-[#F2B705]/50">
                  {mission.storyNumber ? `STORY ${mission.storyNumber}` : 'STORY'}
                </span>
              )}
              {mission.isSurvival && (
                <span className="inline-flex items-center gap-1 text-[11px] font-semibold px-2 py-0.5 rounded bg-orange-500/20 text-orange-300 border border-orange-500/50">
                  <Layers className="w-3 h-3" />
                  SURVIVAL · {mission.phases.length} PHASES
                </span>
              )}
            </div>
            <h2 className="font-display text-2xl font-bold tracking-wide text-white leading-tight">
              {mission.number ? `${mission.number}. ` : ''}
              {mission.name}
            </h2>
            {mission.field && (
              <button
                onClick={() => stage && onSelectStage(stage.id)}
                disabled={!stage}
                className="mt-1 inline-flex items-center gap-1.5 text-sm text-sky-300 hover:text-sky-200 disabled:text-slate-400 transition-colors cursor-pointer disabled:cursor-default"
              >
                <MapPin className="w-3.5 h-3.5" />
                <span>{mission.field}</span>
                {stage && <ChevronRight className="w-3.5 h-3.5" />}
              </button>
            )}
          </div>

          <div className="flex items-center gap-2 shrink-0">
            <button
              onClick={() => onToggleComplete(mission.id)}
              className={`inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-semibold border transition-colors cursor-pointer ${
                isCompleted
                  ? 'bg-emerald-500/20 text-emerald-300 border-emerald-500/50 hover:bg-emerald-500/30'
                  : 'bg-slate-800/80 text-slate-300 border-slate-700 hover:border-slate-500'
              }`}
            >
              {isCompleted ? <CheckCircle2 className="w-4 h-4" /> : <Circle className="w-4 h-4" />}
              {isCompleted ? 'Cleared' : 'Mark Cleared'}
            </button>
            <button
              onClick={onClose}
              className="p-1.5 rounded-md bg-slate-800/70 hover:bg-slate-700 text-slate-300 hover:text-white border border-slate-700/70 cursor-pointer"
              aria-label="Close briefing"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        <div className="p-6 space-y-6">
          {/* SIGNATURE: NORN Optimal Loadout + Flagship In-Game ENEMY Banner */}
          {loadout.totalTargets > 0 && (
            <section className="rounded-xl border border-[#E63946]/35 bg-gradient-to-br from-[#191F2C] via-[#141A24] to-[#1A131A] p-4 shadow-lg space-y-4">
              <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
                <div className="space-y-1">
                  <div className="flex items-center gap-2">
                    <Sparkles className="w-4 h-4 text-[#F2B705]" />
                    <h3 className="font-display text-sm font-bold uppercase tracking-widest text-[#F2B705]">
                      NORN Tactical Loadout ({loadout.totalTargets} Target
                      {loadout.totalTargets > 1 ? 's' : ''})
                    </h3>
                  </div>
                  <p className="text-xs text-slate-400">
                    Optimal element, Slash/Crush/Pierce damage type, and Blood Arts computed from mission targets.
                  </p>
                </div>

                {flagship && (
                  <EnemyBanner
                    aragami={flagship}
                    extraCount={Math.max(0, loadout.totalTargets - 1)}
                    size="drawer"
                    onClick={() => onSelectAragami(flagship.id)}
                  />
                )}
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
                {/* Best Weapon Element */}
                <div className="rounded-md bg-[#0E131B]/90 border border-slate-800 p-3">
                  <div className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mb-2 flex items-center gap-1.5">
                    <Swords className="w-3.5 h-3.5 text-sky-400" />
                    Bring Weapon Element
                  </div>
                  {loadout.bestElements.length > 0 ? (
                    <div className="space-y-1.5">
                      {loadout.bestElements.slice(0, 3).map((rec, i) => (
                        <div key={rec.element} className="flex items-center justify-between gap-2">
                          <ElementBadge element={rec.element} variant="weak" />
                          <span className="font-mono-num text-[11px] text-slate-300">
                            {rec.weakCount}/{loadout.totalTargets} weak
                            {rec.resistCount > 0 && (
                              <span className="text-rose-400 ml-1">({rec.resistCount} res)</span>
                            )}
                          </span>
                          {i === 0 && (
                            <span className="text-[10px] font-bold text-emerald-300 bg-emerald-500/15 px-1.5 py-0.5 rounded">
                              TOP
                            </span>
                          )}
                        </div>
                      ))}
                    </div>
                  ) : (
                    <p className="text-xs text-slate-400">Non-elemental / raw physical recommended.</p>
                  )}
                </div>

                {/* Incoming Elemental Threats */}
                <div className="rounded-md bg-[#0E131B]/90 border border-slate-800 p-3">
                  <div className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mb-2 flex items-center gap-1.5">
                    <ShieldAlert className="w-3.5 h-3.5 text-rose-400" />
                    Defend Against
                  </div>
                  {loadout.incomingThreats.length > 0 ? (
                    <div className="flex flex-wrap gap-1.5">
                      {loadout.incomingThreats.map((th) => (
                        <ElementBadge key={th.element} element={th.element} variant="attack" />
                      ))}
                    </div>
                  ) : (
                    <p className="text-xs text-slate-400">Pure physical attacks only.</p>
                  )}
                </div>

                {/* Recommended Physical Damage Types */}
                <div className="rounded-md bg-[#0E131B]/90 border border-slate-800 p-3">
                  <div className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mb-2">
                    Damage Type (Slash / Crush / Pierce)
                  </div>
                  {loadout.physicalCounts.length > 0 ? (
                    <div className="flex flex-wrap gap-1.5">
                      {loadout.physicalCounts.map((pc) => (
                        <div key={pc.type} className="inline-flex items-center gap-1">
                          <PhysicalBadge type={pc.type} />
                          <span className="font-mono-num text-[11px] text-slate-400">×{pc.count}</span>
                        </div>
                      ))}
                    </div>
                  ) : (
                    <p className="text-xs text-slate-400">All blade & gun types viable.</p>
                  )}
                </div>
              </div>
            </section>
          )}

          {/* Recommended Blood Arts for This Mission */}
          {recommendedArts.length > 0 && (
            <section className="rounded-xl bg-[#141B26] border border-[#F2B705]/35 p-4 space-y-3">
              <div className="flex items-center justify-between gap-2">
                <h3 className="font-display text-sm font-bold uppercase tracking-widest text-[#FCD34D] flex items-center gap-2">
                  <Sparkles className="w-4 h-4 text-[#F2B705]" />
                  Recommended Blood Arts for This Mission
                </h3>
                <span className="text-[11px] text-slate-400">Click any Blood Art to inspect Ranks I–IV</span>
              </div>

              <div className="grid grid-cols-1 gap-2.5">
                {recommendedArts.map((rec, idx) => (
                  <button
                    key={rec.art.id}
                    onClick={() => onSelectBloodArt(rec.art)}
                    className="w-full text-left rounded-lg bg-[#0D131C] hover:bg-[#172130] border border-slate-800 hover:border-[#F2B705]/60 p-3 transition-all cursor-pointer group"
                  >
                    <div className="flex flex-wrap items-center justify-between gap-2 mb-1">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="font-mono-num text-[10px] font-bold px-1.5 py-0.5 rounded bg-[#F2B705]/20 text-[#FCD34D]">
                          #{idx + 1}
                        </span>
                        <span className="font-display font-bold text-base text-white group-hover:text-[#FCD34D]">
                          {rec.art.name}
                        </span>
                        <span className="text-xs font-semibold text-sky-300">{rec.art.weapon}</span>
                        <span className="text-[10px] font-mono-num px-1.5 py-0.5 rounded bg-slate-800 text-slate-300">
                          {rec.art.attackSlot}
                        </span>
                      </div>
                      <div className="flex items-center gap-1.5">
                        <PhysicalBadge type={rec.physicalType} compact />
                        <span className="text-[10px] font-semibold px-1.5 py-0.5 rounded bg-[#E63946]/20 text-[#FF858F] border border-[#E63946]/40">
                          {rec.roleTag}
                        </span>
                      </div>
                    </div>
                    <p className="text-xs text-slate-300 leading-relaxed">{rec.reason}</p>
                  </button>
                ))}
              </div>
            </section>
          )}

          {/* Mission Notes */}
          {mission.notes && !mission.isSurvival && (
            <section className="rounded-lg bg-[#141B26] border border-[#263245] px-4 py-3">
              <div className="text-[11px] font-semibold uppercase tracking-wider text-slate-400 mb-1">
                Field Notes & Briefing
              </div>
              <p className="text-sm text-slate-200 leading-relaxed">{mission.notes}</p>
            </section>
          )}

          {/* Phases & Target Aragami Breakdown + Equipped Weapon "Where to Hit" Selector */}
          <section className="space-y-4">
            <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2.5">
              <h3 className="font-display text-sm font-bold uppercase tracking-widest text-slate-300 flex items-center gap-2">
                <Swords className="w-4 h-4 text-[#E63946]" />
                {mission.isSurvival ? `Survival Phases (${mission.phases.length})` : 'Target Aragami Intel'}
              </h3>

              {/* Equipped Weapon Selector -> live per-weapon WHERE TO HIT */}
              <div className="flex flex-wrap items-center gap-1.5 text-xs">
                <span className="inline-flex items-center gap-1 text-[10px] uppercase tracking-wider font-bold text-[#FCD34D]">
                  <Crosshair className="w-3 h-3" /> My Loadout:
                </span>
                <select
                  value={equippedBlade}
                  onChange={(e) => updateBlade(e.target.value as BladeWeapon)}
                  aria-label="Equipped blade weapon"
                  className="px-2 py-1 rounded bg-[#0D131C] border border-[#2B3B52] text-xs text-white focus:outline-none focus:border-[#F2B705]"
                >
                  <option value="All">Any Blade</option>
                  {(Object.keys(BLADE_WEAPON_MAP) as Exclude<BladeWeapon, 'All'>[]).map((w) => (
                    <option key={w} value={w}>
                      {w} ({BLADE_WEAPON_MAP[w].label})
                    </option>
                  ))}
                </select>
                <select
                  value={equippedGun}
                  onChange={(e) => updateGun(e.target.value as GunWeapon)}
                  aria-label="Equipped gun type"
                  className="px-2 py-1 rounded bg-[#0D131C] border border-[#2B3B52] text-xs text-white focus:outline-none focus:border-sky-400"
                >
                  <option value="All">Any Gun</option>
                  {(Object.keys(GUN_WEAPON_MAP) as Exclude<GunWeapon, 'All'>[]).map((g) => (
                    <option key={g} value={g}>
                      {g} ({GUN_WEAPON_MAP[g].label})
                    </option>
                  ))}
                </select>
              </div>
            </div>

            {mission.phases.map((phase) => {
              const phaseTargets = phase.targetIds.map((id) => aragamiById[id]).filter(Boolean);
              const phaseStage = phase.fieldId ? stageById[phase.fieldId] : undefined;
              return (
                <div
                  key={phase.phase}
                  className="rounded-lg bg-[#141B26] border border-[#263245] p-4 space-y-3"
                >
                  <div className="flex flex-wrap items-center justify-between gap-2 border-b border-slate-800 pb-2">
                    <div className="flex items-center gap-2">
                      {mission.isSurvival && (
                        <span className="font-mono-num text-xs font-bold px-2 py-0.5 rounded bg-orange-500/20 text-orange-300 border border-orange-500/40">
                          PHASE {phase.phase}
                        </span>
                      )}
                      <span className="text-sm font-semibold text-white">{phase.rawTargets}</span>
                    </div>
                    {phase.field && (
                      <button
                        onClick={() => phaseStage && onSelectStage(phaseStage.id)}
                        disabled={!phaseStage}
                        className="text-xs text-sky-300 hover:underline inline-flex items-center gap-1 cursor-pointer disabled:cursor-default"
                      >
                        <MapPin className="w-3 h-3" />
                        {phase.field}
                      </button>
                    )}
                  </div>

                  {phase.notes && (
                    <p className="text-xs text-slate-300 bg-[#0D131C] rounded px-3 py-2 border border-slate-800/80">
                      {phase.notes}
                    </p>
                  )}

                  {phaseTargets.length > 0 ? (
                    <div className="grid grid-cols-1 gap-2.5">
                      {phaseTargets.map((ar) => (
                        <button
                          key={ar.id}
                          onClick={() => onSelectAragami(ar.id)}
                          className="w-full text-left rounded-lg bg-[#0E141D] hover:bg-[#17202E] border border-slate-800 hover:border-[#E63946]/50 p-3 transition-all flex items-start gap-3 cursor-pointer group"
                        >
                          <AragamiPortrait aragami={ar} size="sm" />
                          <div className="min-w-0 flex-1 space-y-1.5">
                            <div className="flex items-center justify-between gap-2">
                              <div className="flex items-center gap-2 min-w-0">
                                <span className="font-display font-bold text-base text-white group-hover:text-[#FF7A85] truncate">
                                  {ar.name}
                                </span>
                                <span className="text-[10px] uppercase font-mono-num px-1.5 py-0.5 rounded bg-slate-800 text-slate-400">
                                  {ar.size}
                                </span>
                              </div>
                              <ChevronRight className="w-4 h-4 text-slate-500 group-hover:text-white shrink-0" />
                            </div>

                            <div className="flex flex-wrap items-center gap-x-3 gap-y-1.5 text-xs">
                              <div className="flex items-center gap-1 flex-wrap">
                                <span className="text-[10px] uppercase text-slate-500 font-semibold">Weak:</span>
                                {ar.weaknesses.length > 0 ? (
                                  ar.weaknesses.map((el) => (
                                    <ElementBadge key={el} element={el} variant="weak" compact />
                                  ))
                                ) : (
                                  <span className="text-slate-500 text-[11px]">None</span>
                                )}
                              </div>
                              <div className="flex items-center gap-1 flex-wrap">
                                <span className="text-[10px] uppercase text-slate-500 font-semibold">Atk:</span>
                                {ar.attackElements.map((el) => (
                                  <ElementBadge key={el} element={el} variant="attack" compact />
                                ))}
                              </div>
                              {ar.physicalWeaknesses.length > 0 && (
                                <div className="flex items-center gap-1 flex-wrap">
                                  <span className="text-[10px] uppercase text-slate-500 font-semibold">Dmg:</span>
                                  {ar.physicalWeaknesses.map((pt) => (
                                    <PhysicalBadge key={pt} type={pt} compact />
                                  ))}
                                </div>
                              )}
                            </div>

                            {ar.breakableParts.length > 0 && (
                              <div className="text-[11px] text-slate-400">
                                <span className="text-slate-500 font-semibold">Bonds: </span>
                                {ar.breakableParts.join(' · ')}
                              </div>
                            )}

                            {/* Weapon-Specific Best Parts to Hit & Avoid Strip */}
                            {(() => {
                              const guide = getWeaponHitGuideForAragami(ar, equippedBlade, equippedGun);
                              if (!guide.bladeHits.length && !guide.gunHits.length && !guide.note) return null;
                              return (
                                <div className="space-y-1 pt-1.5 border-t border-slate-800/70">
                                  {guide.note && <p className="text-[11px] text-slate-400">{guide.note}</p>}
                                  {guide.bladeHits.length > 0 && (
                                    <div className="flex flex-wrap items-center gap-1.5">
                                      <span className="text-[10px] uppercase tracking-wider text-emerald-300 font-bold">
                                        {equippedBlade === 'All' ? 'Best Parts:' : `Hit (${equippedBlade}):`}
                                      </span>
                                      {guide.bladeHits.map((sp) => (
                                        <span
                                          key={`${sp.part}-${sp.mode}-${sp.type}`}
                                          className={`inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-[10px] font-mono-num border ${
                                            sp.dmgPct !== null && sp.dmgPct >= 70
                                              ? 'bg-[#E63946]/22 text-[#FFE58F] border-[#F2B705]/50 font-bold'
                                              : 'bg-[#141D2A] text-slate-200 border-slate-700/80'
                                          }`}
                                        >
                                          <span className="font-sans font-semibold text-white">{sp.part}</span>
                                          <span className="text-slate-300">
                                            ({sp.mode === 'Gun' ? 'Gun ' : ''}
                                            {sp.type === 'Sunder' ? 'Slash' : sp.type}
                                            {sp.dmgPct !== null ? ` ${sp.dmgPct}% · ${sp.multLabel}` : ''})
                                          </span>
                                        </span>
                                      ))}
                                      {guide.bladeAvoid.length > 0 && (
                                        <span className="text-[10px] text-slate-400">
                                          · Avoid: {guide.bladeAvoid.map((a) => `${a.part} (${a.dmgPct}%)`).join(', ')}
                                        </span>
                                      )}
                                    </div>
                                  )}

                                  {guide.gunHits.length > 0 && (
                                    <div className="flex flex-wrap items-center gap-1.5">
                                      <span className="text-[10px] uppercase tracking-wider text-sky-300 font-bold">
                                        Shoot ({equippedGun}):
                                      </span>
                                      {guide.gunHits.map((sp) => (
                                        <span
                                          key={`gun-${sp.part}-${sp.type}`}
                                          className="inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-[10px] font-mono-num border bg-sky-500/15 text-sky-200 border-sky-400/45 font-semibold"
                                        >
                                          <span className="font-sans font-semibold text-white">{sp.part}</span>
                                          <span>
                                            ({sp.type} {sp.dmgPct}% · {sp.multLabel})
                                          </span>
                                        </span>
                                      ))}
                                    </div>
                                  )}
                                </div>
                              );
                            })()}
                          </div>
                        </button>
                      ))}
                    </div>
                  ) : (
                    <div className="text-xs text-slate-400 italic">
                      Training / special mission target — no combat Aragami dossier linked.
                    </div>
                  )}
                </div>
              );
            })}
          </section>

          {/* Stage Salvage Materials available at THIS Mission's Rank */}
          {stage && (
            <section className="rounded-lg bg-[#141B26] border border-[#263245] p-4 space-y-3">
              <div className="flex items-center justify-between gap-2">
                <h3 className="font-display text-sm font-bold uppercase tracking-widest text-slate-200 flex items-center gap-2">
                  <Package className="w-4 h-4 text-emerald-400" />
                  Stage Salvage — {stage.name}
                  {salvageTier && (
                    <span className="font-mono-num text-xs text-emerald-300 bg-emerald-500/15 border border-emerald-500/35 px-2 py-0.5 rounded">
                      {salvageTier.tier}
                    </span>
                  )}
                </h3>
                <button
                  onClick={() => onSelectStage(stage.id)}
                  className="text-xs text-sky-300 hover:text-sky-200 font-medium cursor-pointer"
                >
                  Open Map & All Ranks →
                </button>
              </div>

              {uniqueSalvageItems.length > 0 ? (
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-1.5 max-h-60 overflow-y-auto pr-1">
                  {uniqueSalvageItems.map((it) => (
                    <div
                      key={it.id}
                      className="flex items-center justify-between gap-2 rounded bg-[#0E141D] border border-slate-800/90 px-2.5 py-1.5 text-xs"
                    >
                      <span className="text-slate-200 font-medium truncate">{it.name}</span>
                      <span className="font-mono-num text-[10px] text-slate-400 shrink-0">{it.node}</span>
                    </div>
                  ))}
                </div>
              ) : (
                <p className="text-xs text-slate-400">
                  Arena / story stage — materials in this mission come from Aragami drops and mission rewards.
                </p>
              )}
            </section>
          )}
        </div>
      </aside>
    </div>
  );
};
