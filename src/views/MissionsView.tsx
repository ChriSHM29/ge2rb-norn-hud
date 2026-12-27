import React, { useMemo, useState } from 'react';
import {
  CheckCircle2,
  Circle,
  Filter,
  Layers,
  MapPin,
  Search,
  Sparkles,
  RotateCcw,
} from 'lucide-react';
import { Aragami, BloodArt, ElementType, Mission, PhysicalType, Stage } from '../types';
import {
  CATEGORY_STYLE,
  computeMissionLoadout,
  getFlagshipTarget,
  recommendBloodArtsForMission,
} from '../utils/tactical';
import { ElementBadge, PhysicalBadge } from '../components/TacticalIcons';
import { EnemyBanner } from '../components/EnemyBanner';

interface MissionsViewProps {
  missions: Mission[];
  aragamiById: Record<string, Aragami>;
  bloodArts: BloodArt[];
  stages: Stage[];
  completedSet: Set<string>;
  onToggleComplete: (id: string) => void;
  onSelectMission: (mission: Mission) => void;
  onSelectAragami: (id: string) => void;
  onSelectBloodArt: (art: BloodArt) => void;
  initialStageFilter?: string;
}

const CATEGORIES = [
  'All',
  'Standard',
  'Hard',
  'Extra Story',
  'Special Duties',
  'DLC',
  'Special Duties (DLC)',
];

const RANKS = Array.from({ length: 15 }, (_, i) => i + 1);
const ELEMENTS: ElementType[] = ['Blaze', 'Freeze', 'Spark', 'Divine'];
const PHYS_TYPES: PhysicalType[] = ['Sunder', 'Crush', 'Pierce'];

export const MissionsView: React.FC<MissionsViewProps> = ({
  missions,
  aragamiById,
  bloodArts,
  stages,
  completedSet,
  onToggleComplete,
  onSelectMission,
  onSelectAragami,
  onSelectBloodArt,
  initialStageFilter = '',
}) => {
  const [search, setSearch] = useState('');
  const [category, setCategory] = useState('All');
  const [rank, setRank] = useState<number | 'All'>('All');
  const [stageId, setStageId] = useState(initialStageFilter);
  const [weakElement, setWeakElement] = useState<ElementType | 'All'>('All');
  const [physFilter, setPhysFilter] = useState<PhysicalType | 'All'>('All');
  const [storyOnly, setStoryOnly] = useState(false);
  const [survivalOnly, setSurvivalOnly] = useState(false);
  const [hideCleared, setHideCleared] = useState(false);
  const [visibleLimit, setVisibleLimit] = useState(40);

  const categoryCounts = useMemo(() => {
    const counts: Record<string, number> = { All: missions.length };
    for (const m of missions) {
      counts[m.category] = (counts[m.category] || 0) + 1;
    }
    return counts;
  }, [missions]);

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return missions.filter((m) => {
      if (category !== 'All' && m.category !== category) return false;
      if (rank !== 'All' && m.rank !== rank) return false;
      if (stageId && m.fieldId !== stageId && !m.phases.some((p) => p.fieldId === stageId)) return false;
      if (storyOnly && !m.isStory) return false;
      if (survivalOnly && !m.isSurvival) return false;
      if (hideCleared && completedSet.has(m.id)) return false;
      if (weakElement !== 'All') {
        const hasWeak = m.targetIds.some((tid) => aragamiById[tid]?.weaknesses.includes(weakElement));
        if (!hasWeak) return false;
      }
      if (physFilter !== 'All') {
        const hasPhys = m.targetIds.some((tid) => aragamiById[tid]?.physicalWeaknesses.includes(physFilter));
        if (!hasPhys) return false;
      }
      if (q) {
        const targetNames = m.targetIds.map((tid) => aragamiById[tid]?.name || '').join(' ');
        const hay = `${m.name} ${m.field} ${m.notes} ${m.subGroup} ${targetNames} ${m.phases
          .map((p) => p.rawTargets)
          .join(' ')}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [
    missions,
    aragamiById,
    search,
    category,
    rank,
    stageId,
    weakElement,
    physFilter,
    storyOnly,
    survivalOnly,
    hideCleared,
    completedSet,
  ]);

  const hasActiveFilters =
    search !== '' ||
    category !== 'All' ||
    rank !== 'All' ||
    stageId !== '' ||
    weakElement !== 'All' ||
    physFilter !== 'All' ||
    storyOnly ||
    survivalOnly ||
    hideCleared;

  const resetFilters = () => {
    setSearch('');
    setCategory('All');
    setRank('All');
    setStageId('');
    setWeakElement('All');
    setPhysFilter('All');
    setStoryOnly(false);
    setSurvivalOnly(false);
    setHideCleared(false);
    setVisibleLimit(40);
  };

  return (
    <div className="space-y-4">
      {/* Category Strip */}
      <div className="flex flex-wrap items-center gap-1.5">
        {CATEGORIES.map((cat) => {
          const active = category === cat;
          return (
            <button
              key={cat}
              onClick={() => {
                setCategory(cat);
                setVisibleLimit(40);
              }}
              className={`px-3 py-1.5 rounded-md text-xs font-semibold border transition-colors cursor-pointer flex items-center gap-1.5 ${
                active
                  ? 'bg-[#E63946] text-white border-[#E63946] shadow-[0_0_14px_rgba(230,57,70,0.3)]'
                  : 'bg-[#141B26] text-slate-300 border-[#263245] hover:border-slate-500 hover:text-white'
              }`}
            >
              <span>{cat}</span>
              <span
                className={`font-mono-num text-[11px] px-1.5 py-0.2 rounded ${
                  active ? 'bg-black/25 text-white' : 'bg-slate-800 text-slate-400'
                }`}
              >
                {categoryCounts[cat] || 0}
              </span>
            </button>
          );
        })}
      </div>

      {/* Filter Bar */}
      <div className="norn-panel rounded-xl p-4 space-y-3">
        <div className="grid grid-cols-1 md:grid-cols-12 gap-3">
          {/* Search */}
          <div className="md:col-span-4 relative">
            <Search className="w-4 h-4 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
            <input
              type="text"
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                setVisibleLimit(40);
              }}
              placeholder="Search mission, Aragami, or notes..."
              className="w-full pl-9 pr-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-white placeholder:text-slate-500 focus:outline-none focus:border-[#E63946]"
            />
          </div>

          {/* Stage Selector */}
          <div className="md:col-span-3">
            <select
              value={stageId}
              onChange={(e) => {
                setStageId(e.target.value);
                setVisibleLimit(40);
              }}
              aria-label="Filter by stage"
              className="w-full px-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-slate-200 focus:outline-none focus:border-[#E63946]"
            >
              <option value="">All Stages ({stages.length})</option>
              {stages.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name} ({s.missionCount})
                </option>
              ))}
            </select>
          </div>

          {/* Target Element & Damage Type Filters */}
          <div className="md:col-span-5 flex items-center gap-2 flex-wrap">
            <div className="flex items-center gap-1 flex-wrap">
              <span className="text-[10px] uppercase tracking-wider text-slate-400 font-semibold flex items-center gap-1 mr-0.5">
                <Filter className="w-3 h-3" /> Elem:
              </span>
              {ELEMENTS.map((el) => (
                <button
                  key={el}
                  onClick={() => setWeakElement(weakElement === el ? 'All' : el)}
                  className={`cursor-pointer rounded transition-opacity ${
                    weakElement === el ? 'ring-2 ring-white/80 opacity-100' : 'opacity-70 hover:opacity-100'
                  }`}
                >
                  <ElementBadge element={el} variant="weak" compact />
                </button>
              ))}
            </div>

            <div className="flex items-center gap-1 flex-wrap">
              <span className="text-[10px] uppercase tracking-wider text-slate-400 font-semibold mr-0.5">
                Dmg:
              </span>
              {PHYS_TYPES.map((pt) => (
                <button
                  key={pt}
                  onClick={() => setPhysFilter(physFilter === pt ? 'All' : pt)}
                  className={`cursor-pointer rounded transition-opacity ${
                    physFilter === pt ? 'ring-2 ring-white/80 opacity-100' : 'opacity-70 hover:opacity-100'
                  }`}
                >
                  <PhysicalBadge type={pt} compact />
                </button>
              ))}
            </div>
          </div>
        </div>

        {/* Rank Pills + Quick Toggles */}
        <div className="flex flex-wrap items-center justify-between gap-3 pt-2 border-t border-slate-800/80">
          <div className="flex flex-wrap items-center gap-1">
            <span className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mr-1.5">
              Rank:
            </span>
            <button
              onClick={() => setRank('All')}
              className={`font-mono-num px-2 py-1 rounded text-xs font-semibold border cursor-pointer ${
                rank === 'All'
                  ? 'bg-[#E63946] text-white border-[#E63946]'
                  : 'bg-[#0D131C] text-slate-400 border-slate-800 hover:text-white'
              }`}
            >
              ALL
            </button>
            {RANKS.map((r) => (
              <button
                key={r}
                onClick={() => {
                  setRank(rank === r ? 'All' : r);
                  setVisibleLimit(40);
                }}
                className={`font-mono-num w-8 py-1 rounded text-xs font-semibold border cursor-pointer transition-colors ${
                  rank === r
                    ? 'bg-[#E63946] text-white border-[#E63946]'
                    : 'bg-[#0D131C] text-slate-400 border-slate-800 hover:border-slate-600 hover:text-white'
                }`}
              >
                {String(r).padStart(2, '0')}
              </button>
            ))}
          </div>

          <div className="flex flex-wrap items-center gap-2 text-xs">
            <label className="inline-flex items-center gap-1.5 text-slate-300 cursor-pointer select-none">
              <input
                type="checkbox"
                checked={storyOnly}
                onChange={(e) => setStoryOnly(e.target.checked)}
                className="accent-[#F2B705]"
              />
              Story Only
            </label>
            <label className="inline-flex items-center gap-1.5 text-slate-300 cursor-pointer select-none">
              <input
                type="checkbox"
                checked={survivalOnly}
                onChange={(e) => setSurvivalOnly(e.target.checked)}
                className="accent-orange-500"
              />
              Survival Only
            </label>
            <label className="inline-flex items-center gap-1.5 text-slate-300 cursor-pointer select-none">
              <input
                type="checkbox"
                checked={hideCleared}
                onChange={(e) => setHideCleared(e.target.checked)}
                className="accent-emerald-500"
              />
              Hide Cleared
            </label>
            {hasActiveFilters && (
              <button
                onClick={resetFilters}
                className="inline-flex items-center gap-1 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-300 hover:text-white border border-slate-700 cursor-pointer"
              >
                <RotateCcw className="w-3 h-3" />
                Reset
              </button>
            )}
          </div>
        </div>
      </div>

      {/* Results Header */}
      <div className="flex items-center justify-between text-xs text-slate-400 px-1">
        <span>
          Showing <strong className="text-white font-mono-num">{Math.min(visibleLimit, filtered.length)}</strong> of{' '}
          <strong className="text-white font-mono-num">{filtered.length}</strong> missions
        </span>
        <span>Click any mission for full Tactical Briefing, Top 3 Blood Arts & Stage Salvage</span>
      </div>

      {/* Mission Cards with In-Game ENEMY Face Banner on the Right */}
      <div className="space-y-2.5">
        {filtered.slice(0, visibleLimit).map((m) => {
          const isCleared = completedSet.has(m.id);
          const targets = m.targetIds.map((id) => aragamiById[id]).filter(Boolean);
          const flagship = getFlagshipTarget(m, aragamiById);
          const loadout = computeMissionLoadout(m, aragamiById);
          const recommendedArts = recommendBloodArtsForMission(m, aragamiById, bloodArts);
          const topArt = recommendedArts[0];

          return (
            <div
              key={m.id}
              onClick={() => onSelectMission(m)}
              className={`norn-card rounded-xl px-4 py-3.5 flex flex-col lg:flex-row lg:items-center gap-4 cursor-pointer ${
                isCleared ? 'opacity-75 border-emerald-500/30' : ''
              }`}
            >
              {/* LEFT: Checkmark + Mission Identity + Targets */}
              <div className="flex items-start gap-3 min-w-0 lg:w-[36%]">
                <button
                  onClick={(e) => {
                    e.stopPropagation();
                    onToggleComplete(m.id);
                  }}
                  title={isCleared ? 'Mark incomplete' : 'Mark mission cleared'}
                  className={`mt-0.5 shrink-0 transition-colors cursor-pointer ${
                    isCleared ? 'text-emerald-400' : 'text-slate-600 hover:text-slate-300'
                  }`}
                >
                  {isCleared ? <CheckCircle2 className="w-5 h-5" /> : <Circle className="w-5 h-5" />}
                </button>

                <div className="min-w-0 flex-1 space-y-1.5">
                  <div className="flex flex-wrap items-center gap-1.5">
                    {m.rank && (
                      <span className="font-mono-num text-[11px] font-bold px-1.5 py-0.5 rounded bg-[#E63946]/18 text-[#FF7A85] border border-[#E63946]/40">
                        R{String(m.rank).padStart(2, '0')}
                      </span>
                    )}
                    <span
                      className={`text-[10px] font-semibold px-1.5 py-0.5 rounded border ${
                        CATEGORY_STYLE[m.category] || 'bg-slate-700/40 text-slate-300 border-slate-600'
                      }`}
                    >
                      {m.category}
                    </span>
                    {m.isStory && (
                      <span className="text-[10px] font-semibold px-1.5 py-0.5 rounded bg-[#F2B705]/16 text-[#FCD34D] border border-[#F2B705]/40">
                        {m.storyNumber ? `Story ${m.storyNumber}` : 'Story'}
                      </span>
                    )}
                    {m.isSurvival && (
                      <span className="inline-flex items-center gap-1 text-[10px] font-semibold px-1.5 py-0.5 rounded bg-orange-500/20 text-orange-300 border border-orange-500/40">
                        <Layers className="w-2.5 h-2.5" />
                        {m.phases.length}P Survival
                      </span>
                    )}
                  </div>

                  <div>
                    <h3 className="font-display font-bold text-lg text-white leading-tight truncate">
                      {m.number ? `${m.number}. ` : ''}
                      {m.name}
                    </h3>
                    {m.field && (
                      <div className="flex items-center gap-1 text-xs text-sky-300/90 mt-0.5">
                        <MapPin className="w-3 h-3 shrink-0" />
                        <span className="truncate">{m.field}</span>
                      </div>
                    )}
                  </div>

                  {/* Clickable target pills */}
                  <div className="flex flex-wrap items-center gap-1 pt-0.5">
                    {targets.length > 0 ? (
                      targets.slice(0, 4).map((ar) => (
                        <button
                          key={ar.id}
                          onClick={(e) => {
                            e.stopPropagation();
                            onSelectAragami(ar.id);
                          }}
                          className={`text-[11px] px-2 py-0.5 rounded border transition-colors cursor-pointer ${
                            flagship && ar.id === flagship.id
                              ? 'bg-[#F2B705]/14 text-[#FDE68A] border-[#F2B705]/40 font-semibold hover:bg-[#F2B705]/25'
                              : 'bg-[#0D131C] text-slate-300 border-slate-800 hover:border-slate-500 hover:text-white'
                          }`}
                        >
                          {ar.name}
                        </button>
                      ))
                    ) : (
                      <span className="text-xs text-slate-400">{m.phases[0]?.rawTargets}</span>
                    )}
                    {targets.length > 4 && (
                      <span className="font-mono-num text-[10px] text-slate-400 px-1.5">
                        +{targets.length - 4} more
                      </span>
                    )}
                  </div>
                </div>
              </div>

              {/* CENTER: Visual Recommendations — Element + Slash/Crush/Pierce Damage + Blood Art */}
              <div className="flex-1 min-w-0 rounded-lg bg-[#0D131C]/90 border border-slate-800/90 px-3.5 py-2.5 space-y-2">
                {/* Row 1: Recommended Element + Recommended Physical Damage */}
                <div className="flex flex-wrap items-center gap-x-4 gap-y-1.5">
                  <div className="flex items-center gap-1.5 flex-wrap">
                    <span className="text-[10px] uppercase tracking-wider text-slate-400 font-bold w-14 shrink-0">
                      Element
                    </span>
                    {loadout.bestElements.length > 0 ? (
                      loadout.bestElements.slice(0, 2).map((rec) => (
                        <ElementBadge key={rec.element} element={rec.element} variant="weak" compact />
                      ))
                    ) : (
                      <span className="text-[11px] text-slate-500">Non-Elemental</span>
                    )}
                  </div>

                  <div className="flex items-center gap-1.5 flex-wrap">
                    <span className="text-[10px] uppercase tracking-wider text-slate-400 font-bold shrink-0">
                      Damage
                    </span>
                    {loadout.physicalCounts.length > 0 ? (
                      loadout.physicalCounts.map((pc) => (
                        <PhysicalBadge key={pc.type} type={pc.type} compact />
                      ))
                    ) : (
                      <span className="text-[11px] text-slate-500">Any</span>
                    )}
                  </div>
                </div>

                {/* Row 2: Top Recommended Blood Art */}
                {topArt && (
                  <div className="flex flex-wrap items-center gap-2 pt-1.5 border-t border-slate-800/80">
                    <span className="text-[10px] uppercase tracking-wider text-[#F2B705] font-bold w-14 shrink-0 flex items-center gap-1">
                      <Sparkles className="w-3 h-3" />
                      Art
                    </span>
                    <button
                      onClick={(e) => {
                        e.stopPropagation();
                        onSelectBloodArt(topArt.art);
                      }}
                      title={`${topArt.art.weapon} · ${topArt.art.name} — ${topArt.reason}`}
                      className="inline-flex items-center gap-1.5 rounded-md bg-[#17202F] hover:bg-[#1E2B3E] border border-[#F2B705]/35 hover:border-[#F2B705]/75 px-2.5 py-1 text-xs transition-colors cursor-pointer max-w-full"
                    >
                      <span className="font-semibold text-[#FCD34D] shrink-0">{topArt.art.weapon}</span>
                      <span className="text-slate-500">·</span>
                      <span className="font-bold text-white truncate">{topArt.art.name}</span>
                      <span className="hidden sm:inline-block text-[10px] px-1.5 py-0.2 rounded bg-[#E63946]/20 text-[#FF858F] border border-[#E63946]/35 shrink-0">
                        {topArt.roleTag}
                      </span>
                    </button>
                    {recommendedArts.length > 1 && (
                      <span className="text-[10px] font-mono-num text-slate-500">
                        +{recommendedArts.length - 1} in briefing
                      </span>
                    )}
                  </div>
                )}
              </div>

              {/* RIGHT: In-Game Style ENEMY Face Cut-in Banner */}
              <div className="shrink-0">
                {flagship ? (
                  <EnemyBanner
                    aragami={flagship}
                    extraCount={Math.max(0, targets.length - 1)}
                    size="card"
                    onClick={(e) => {
                      e.stopPropagation();
                      onSelectAragami(flagship.id);
                    }}
                  />
                ) : (
                  <div className="w-full lg:w-[248px] h-[96px] rounded-lg bg-[#0D131C] border border-slate-800 flex items-center justify-center text-xs text-slate-500 font-mono-num uppercase">
                    Training Simulation
                  </div>
                )}
              </div>
            </div>
          );
        })}

        {filtered.length === 0 && (
          <div className="norn-panel rounded-xl p-10 text-center space-y-2">
            <p className="text-slate-300 font-medium">No missions match your current filters.</p>
            <button
              onClick={resetFilters}
              className="text-xs text-[#FF7A85] hover:underline font-semibold cursor-pointer"
            >
              Reset all mission filters
            </button>
          </div>
        )}
      </div>

      {/* Load More */}
      {filtered.length > visibleLimit && (
        <div className="flex justify-center pt-2">
          <button
            onClick={() => setVisibleLimit((v) => v + 50)}
            className="px-5 py-2.5 rounded-lg bg-[#161E2B] hover:bg-[#1E293B] border border-[#2D3B50] text-sm font-semibold text-white transition-colors cursor-pointer"
          >
            Load More Missions ({filtered.length - visibleLimit} remaining)
          </button>
        </div>
      )}
    </div>
  );
};
