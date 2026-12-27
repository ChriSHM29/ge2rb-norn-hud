import React, { useEffect } from 'react';
import {
  Shield,
  Sparkles,
  Swords,
  X,
  Package,
  MapPin,
  ChevronRight,
  GitBranch,
  Flame,
  Zap,
  Activity,
} from 'lucide-react';
import { Aragami, Mission } from '../types';
import { CATEGORY_STYLE, computeBestFarmMissions } from '../utils/tactical';
import { ElementBadge } from './TacticalIcons';
import { AragamiPortrait } from './AragamiPortrait';
import { HitzoneMatrix } from './HitzoneMatrix';

interface AragamiDrawerProps {
  aragami: Aragami | null;
  missions: Mission[];
  allAragami: Aragami[];
  onSelectMission: (mission: Mission) => void;
  onSelectAragami: (id: string) => void;
  onClose: () => void;
}

export const AragamiDrawer: React.FC<AragamiDrawerProps> = ({
  aragami,
  missions,
  allAragami,
  onSelectMission,
  onSelectAragami,
  onClose,
}) => {
  useEffect(() => {
    if (!aragami) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [aragami, onClose]);

  if (!aragami) return null;

  const appearances = missions.filter((m) => m.targetIds.includes(aragami.id));
  const aragamiById = Object.fromEntries(allAragami.map((a) => [a.id, a]));
  const bestFarms = computeBestFarmMissions(aragami.id, missions, aragamiById);
  const related = aragami.relatedSpecies
    .map((name) => allAragami.find((a) => a.name.toLowerCase() === name.toLowerCase()))
    .filter((a): a is Aragami => Boolean(a && a.id !== aragami.id));

  return (
    <div className="fixed inset-0 z-50 flex justify-end bg-black/70 backdrop-blur-xs" onClick={onClose}>
      <aside
        className="relative w-full max-w-2xl h-full overflow-y-auto bg-[#101620] border-l border-[#2B394E] shadow-2xl flex flex-col"
        onClick={(e) => e.stopPropagation()}
        aria-label="Aragami Tactical Dossier"
      >
        {/* Header */}
        <div className="sticky top-0 z-20 bg-[#101620]/95 backdrop-blur border-b border-[#263245] px-6 py-4 flex items-start justify-between gap-4">
          <div>
            <div className="flex flex-wrap items-center gap-2 mb-1">
              <span className="text-[11px] font-mono-num font-bold uppercase px-2 py-0.5 rounded bg-[#E63946]/18 text-[#FF7A85] border border-[#E63946]/45">
                {aragami.size} ARAGAMI
              </span>
              {aragami.minRank && (
                <span className="text-[11px] font-mono-num px-2 py-0.5 rounded bg-slate-800 text-slate-300 border border-slate-700">
                  FROM RANK {String(aragami.minRank).padStart(2, '0')}
                </span>
              )}
              {aragami.tags.map((tag) => (
                <span
                  key={tag}
                  className="text-[11px] font-semibold px-2 py-0.5 rounded bg-[#F2B705]/16 text-[#FCD34D] border border-[#F2B705]/40"
                >
                  {tag}
                </span>
              ))}
            </div>
            <h2 className="font-display text-2xl font-bold text-white tracking-wide leading-tight">
              {aragami.name}
            </h2>
            <p className="text-xs text-slate-400 mt-0.5">
              {aragami.jpName && <span className="mr-2">{aragami.jpName}</span>}
              {aragami.origin !== 'Unknown' && <span>· Origin: {aragami.origin}</span>}
            </p>
          </div>
          <button
            onClick={onClose}
            className="p-1.5 rounded-md bg-slate-800/70 hover:bg-slate-700 text-slate-300 hover:text-white border border-slate-700/70 cursor-pointer"
            aria-label="Close Aragami dossier"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="p-6 space-y-6">
          {/* Hero Portrait */}
          <AragamiPortrait aragami={aragami} size="lg" />

          {aragami.description && (
            <p className="text-sm text-slate-300 leading-relaxed bg-[#141B26] border border-[#253143] rounded-lg p-4">
              {aragami.description}
            </p>
          )}

          {/* Color-Coded Elemental Matrix */}
          <section className="grid grid-cols-1 sm:grid-cols-3 gap-3">
            <div className="rounded-lg bg-[#141B26] border border-[#263245] p-3.5">
              <div className="text-[11px] uppercase tracking-wider font-semibold text-emerald-300 mb-2 flex items-center gap-1.5">
                <Sparkles className="w-3.5 h-3.5" />
                Weak To
              </div>
              <div className="flex flex-wrap gap-1.5">
                {aragami.weaknesses.length > 0 ? (
                  aragami.weaknesses.map((el) => <ElementBadge key={el} element={el} variant="weak" />)
                ) : (
                  <span className="text-xs text-slate-400">No Elemental Weakness</span>
                )}
              </div>
            </div>

            <div className="rounded-lg bg-[#141B26] border border-[#263245] p-3.5">
              <div className="text-[11px] uppercase tracking-wider font-semibold text-amber-300 mb-2 flex items-center gap-1.5">
                <Flame className="w-3.5 h-3.5" />
                Attack Attribute
              </div>
              <div className="flex flex-wrap gap-1.5">
                {aragami.attackElements.map((el) => (
                  <ElementBadge key={el} element={el} variant="attack" />
                ))}
              </div>
            </div>

            <div className="rounded-lg bg-[#141B26] border border-[#263245] p-3.5">
              <div className="text-[11px] uppercase tracking-wider font-semibold text-slate-400 mb-2 flex items-center gap-1.5">
                <Shield className="w-3.5 h-3.5" />
                Resists
              </div>
              <div className="flex flex-wrap gap-1.5">
                {aragami.resistances.length > 0 ? (
                  aragami.resistances.map((el) => <ElementBadge key={el} element={el} variant="resist" />)
                ) : (
                  <span className="text-xs text-slate-500">None</span>
                )}
              </div>
            </div>
          </section>

          {/* Per-Body-Part Hitzone Damage Matrix (Blade, Gun, Elements + Normal/Enraged) */}
          <HitzoneMatrix
            aragami={aragami}
            allAragami={allAragami}
            onSelectAragami={onSelectAragami}
          />

          {/* Status Effect Resistances & Duration (when available) */}
          {aragami.statusResistances && aragami.statusResistances.length > 0 && (
            <section className="rounded-xl bg-[#141B26] border border-[#263245] p-4 space-y-2.5">
              <h3 className="font-display text-xs font-bold uppercase tracking-widest text-slate-200 flex items-center gap-1.5">
                <Activity className="w-4 h-4 text-purple-400" />
                Status Ailment Resistance & Duration
              </h3>
              <div className="grid grid-cols-2 sm:grid-cols-4 gap-2">
                {aragami.statusResistances.map((st) => (
                  <div
                    key={st.condition}
                    className="rounded-lg bg-[#0D131C] border border-slate-800 p-2.5 space-y-1"
                  >
                    <div className="font-display font-bold text-sm text-purple-200">{st.condition}</div>
                    <div className="font-mono-num text-[11px] text-slate-300">
                      Resist: <strong className="text-white">{st.resistance}</strong>{' '}
                      <span className="text-slate-500">(+{st.increase})</span>
                    </div>
                    <div className="text-[11px] text-emerald-300">{st.duration}</div>
                  </div>
                ))}
              </div>
            </section>
          )}

          {/* Breakable Bonds & Material Prefix */}
          <section className="rounded-lg bg-[#141B26] border border-[#263245] p-4 grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div className="space-y-2">
              <h3 className="font-display text-xs font-bold uppercase tracking-widest text-slate-300 flex items-center gap-1.5">
                <Swords className="w-3.5 h-3.5 text-[#F2B705]" />
                Breakable Parts (Bonds)
              </h3>
              {aragami.breakableParts.length > 0 ? (
                <div className="flex flex-wrap gap-2">
                  {aragami.breakableParts.map((part) => (
                    <span
                      key={part}
                      className="text-xs font-medium px-2.5 py-1 rounded-md bg-[#F2B705]/12 text-[#FDE68A] border border-[#F2B705]/35"
                    >
                      {part}
                    </span>
                  ))}
                </div>
              ) : (
                <p className="text-xs text-slate-500">No breakable bonds (small Aragami).</p>
              )}
            </div>

            <div className="space-y-2 sm:border-l sm:border-slate-800/80 sm:pl-4">
              <div className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold">
                Material Item Prefix
              </div>
              {aragami.itemPrefix.en || aragami.itemPrefix.jp ? (
                <div className="text-sm font-semibold text-sky-300">
                  {aragami.itemPrefix.en || '—'}
                  {aragami.itemPrefix.jp && (
                    <span className="text-slate-400 font-normal ml-2">({aragami.itemPrefix.jp})</span>
                  )}
                </div>
              ) : (
                <p className="text-xs text-slate-500">None / standard Aragami materials.</p>
              )}
            </div>
          </section>

          {/* Material Drops */}
          {aragami.drops.length > 0 && (
            <section className="rounded-lg bg-[#141B26] border border-[#263245] p-4 space-y-2.5">
              <h3 className="font-display text-xs font-bold uppercase tracking-widest text-slate-300 flex items-center gap-1.5">
                <Package className="w-3.5 h-3.5 text-emerald-400" />
                Notable Material Drops ({aragami.drops.length})
              </h3>
              <div className="flex flex-wrap gap-1.5">
                {aragami.drops.map((d) => (
                  <span
                    key={d}
                    className="text-xs px-2.5 py-1 rounded bg-[#0E141D] border border-slate-700/80 text-slate-200"
                  >
                    {d}
                  </span>
                ))}
              </div>
            </section>
          )}

          {/* Related Species */}
          {related.length > 0 && (
            <section className="rounded-lg bg-[#141B26] border border-[#263245] p-4 space-y-2.5">
              <h3 className="font-display text-xs font-bold uppercase tracking-widest text-slate-300 flex items-center gap-1.5">
                <GitBranch className="w-3.5 h-3.5 text-sky-400" />
                Related Species & Variants
              </h3>
              <div className="flex flex-wrap gap-2">
                {related.map((rel) => (
                  <button
                    key={rel.id}
                    onClick={() => onSelectAragami(rel.id)}
                    className="inline-flex items-center gap-2 rounded-md bg-[#0E141D] hover:bg-[#1A2433] border border-slate-700/80 hover:border-[#E63946]/50 px-2.5 py-1.5 text-xs text-slate-200 cursor-pointer transition-colors"
                  >
                    <AragamiPortrait aragami={rel} size="xs" />
                    <span className="font-medium">{rel.name}</span>
                  </button>
                ))}
              </div>
            </section>
          )}

          {/* Best Deterministic Farm Missions by Rank Tier */}
          {bestFarms.length > 0 && (
            <section className="rounded-xl bg-gradient-to-br from-[#142029] via-[#121A24] to-[#131822] border border-emerald-500/40 p-4 space-y-3">
              <div className="flex items-center justify-between gap-2">
                <h3 className="font-display text-sm font-bold uppercase tracking-widest text-emerald-300 flex items-center gap-1.5">
                  <Zap className="w-4 h-4 text-emerald-400" />
                  Best Farm Missions by Rank Tier
                </h3>
                <span className="text-[10px] font-mono-num text-slate-400">
                  Prioritizes 1v1 · Non-Survival · Standard/Free
                </span>
              </div>

              <div className="grid grid-cols-1 gap-2">
                {bestFarms.map((pick) => (
                  <button
                    key={pick.rankRange}
                    onClick={() => onSelectMission(pick.mission)}
                    className="w-full text-left rounded-lg bg-[#0C121A] hover:bg-[#15202E] border border-slate-800 hover:border-emerald-400/60 px-3.5 py-2.5 flex items-center justify-between gap-3 transition-colors cursor-pointer group"
                  >
                    <div className="min-w-0 space-y-1">
                      <div className="flex flex-wrap items-center gap-1.5">
                        <span className="font-mono-num text-[10px] font-bold px-1.5 py-0.5 rounded bg-emerald-500/20 text-emerald-300 border border-emerald-500/45">
                          {pick.tierLabel} ({pick.rankRange})
                        </span>
                        <span className="font-mono-num text-[11px] font-bold text-[#FF7A85]">
                          R{String(pick.mission.rank).padStart(2, '0')}
                        </span>
                        <span
                          className={`text-[10px] font-semibold px-1.5 py-0.5 rounded border ${
                            CATEGORY_STYLE[pick.mission.category] || 'bg-slate-700 text-slate-300 border-slate-600'
                          }`}
                        >
                          {pick.mission.category}
                        </span>
                        <span
                          className={`font-mono-num text-[10px] font-bold px-1.5 py-0.5 rounded ${
                            pick.isSolo
                              ? 'bg-[#F2B705]/20 text-[#FCD34D] border border-[#F2B705]/45'
                              : 'bg-slate-800 text-slate-300'
                          }`}
                        >
                          {pick.fastTag}
                        </span>
                      </div>
                      <div className="font-display font-bold text-base text-white group-hover:text-emerald-300 truncate">
                        {pick.mission.name}
                      </div>
                      <div className="text-[11px] text-slate-400 flex items-center gap-1.5 truncate">
                        <MapPin className="w-3 h-3 text-sky-400 shrink-0" />
                        <span>{pick.mission.field}</span>
                      </div>
                    </div>
                    <ChevronRight className="w-4 h-4 text-slate-500 group-hover:text-emerald-300 shrink-0" />
                  </button>
                ))}
              </div>
            </section>
          )}

          {/* Mission Appearances */}
          <section className="space-y-2.5">
            <h3 className="font-display text-xs font-bold uppercase tracking-widest text-slate-300">
              Appears in {appearances.length} Mission{appearances.length === 1 ? '' : 's'}
            </h3>
            {appearances.length > 0 ? (
              <div className="space-y-1.5 max-h-72 overflow-y-auto pr-1">
                {appearances.map((m) => (
                  <button
                    key={m.id}
                    onClick={() => onSelectMission(m)}
                    className="w-full text-left rounded-md bg-[#141B26] hover:bg-[#1B2535] border border-[#263245] hover:border-[#E63946]/45 px-3.5 py-2.5 flex items-center justify-between gap-3 transition-colors cursor-pointer"
                  >
                    <div className="min-w-0">
                      <div className="flex items-center gap-2">
                        {m.rank && (
                          <span className="font-mono-num text-[11px] font-bold text-[#FF7A85]">
                            R{String(m.rank).padStart(2, '0')}
                          </span>
                        )}
                        <span
                          className={`text-[10px] font-semibold px-1.5 py-0.5 rounded border ${
                            CATEGORY_STYLE[m.category] || 'bg-slate-700 text-slate-300 border-slate-600'
                          }`}
                        >
                          {m.category}
                        </span>
                        <span className="text-sm font-medium text-white truncate">{m.name}</span>
                      </div>
                      {m.field && (
                        <div className="text-[11px] text-slate-400 flex items-center gap-1 mt-0.5">
                          <MapPin className="w-3 h-3" />
                          {m.field}
                        </div>
                      )}
                    </div>
                    <ChevronRight className="w-4 h-4 text-slate-500 shrink-0" />
                  </button>
                ))}
              </div>
            ) : (
              <p className="text-xs text-slate-500">
                Appears as an unscripted / bonus spawn or special event target in GE2RB.
              </p>
            )}
          </section>
        </div>
      </aside>
    </div>
  );
};
