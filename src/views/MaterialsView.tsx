import React, { useMemo, useState } from 'react';
import { Bookmark, BookmarkCheck, MapPin, RotateCcw, Search, Swords, Zap } from 'lucide-react';
import { Aragami, MaterialItem, Mission, Stage } from '../types';
import { computeBestFarmMissions, getFastestSalvageStageId, MATERIAL_CAT_STYLE } from '../utils/tactical';

interface MaterialsViewProps {
  materials: MaterialItem[];
  stages: Stage[];
  missions: Mission[];
  aragamiById: Record<string, Aragami>;
  farmingSet: Set<string>;
  onToggleMaterial: (id: string) => void;
  onSelectStage: (id: string) => void;
  onSelectAragami: (id: string) => void;
  onSelectMission: (m: Mission) => void;
}

const SOURCE_TYPES = ['All', 'Field Salvage', 'Aragami Drop'] as const;

export const MaterialsView: React.FC<MaterialsViewProps> = ({
  materials,
  stages,
  missions,
  aragamiById,
  farmingSet,
  onToggleMaterial,
  onSelectStage,
  onSelectAragami,
  onSelectMission,
}) => {
  const [search, setSearch] = useState('');
  const [sourceType, setSourceType] = useState<string>('All');
  const [category, setCategory] = useState<string>('All');
  const [stageId, setStageId] = useState<string>('');
  const [rankFilter, setRankFilter] = useState<string>('');
  const [farmingOnly, setFarmingOnly] = useState(false);

  const categories = useMemo(() => {
    const s = new Set<string>();
    for (const m of materials) s.add(m.category);
    return ['All', ...Array.from(s).sort()];
  }, [materials]);

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    const rk = rankFilter ? parseInt(rankFilter, 10) : null;
    return materials.filter((m) => {
      if (farmingOnly && !farmingSet.has(m.id)) return false;
      if (sourceType === 'Field Salvage' && m.locations.length === 0) return false;
      if (sourceType === 'Aragami Drop' && m.aragamiSources.length === 0) return false;
      if (category !== 'All' && m.category !== category) return false;
      if (stageId && !m.locations.some((l) => l.stageId === stageId)) return false;
      if (rk && !m.locations.some((l) => rk >= l.minRank && rk <= l.maxRank)) return false;
      if (q) {
        const hay = `${m.name} ${m.jpName} ${m.category} ${m.locations
          .map((l) => `${l.stageName} ${l.node} ${l.tier}`)
          .join(' ')} ${m.aragamiSources.map((a) => `${a.aragamiName} ${a.prefixEn}`).join(' ')}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [materials, search, sourceType, category, stageId, rankFilter, farmingOnly, farmingSet]);

  const hasFilters =
    search !== '' || sourceType !== 'All' || category !== 'All' || stageId !== '' || rankFilter !== '' || farmingOnly;

  const reset = () => {
    setSearch('');
    setSourceType('All');
    setCategory('All');
    setStageId('');
    setRankFilter('');
    setFarmingOnly(false);
  };

  return (
    <div className="space-y-4">
      {/* Filter Panel */}
      <div className="norn-panel rounded-xl p-4 space-y-3">
        <div className="grid grid-cols-1 md:grid-cols-12 gap-3">
          <div className="md:col-span-5 relative">
            <Search className="w-4 h-4 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
            <input
              type="text"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search material (e.g. Tungsten Alloy, Orihalcum, Ogre Fang, 輝石)..."
              className="w-full pl-9 pr-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-white placeholder:text-slate-500 focus:outline-none focus:border-[#E63946]"
            />
          </div>

          <div className="md:col-span-3">
            <select
              value={stageId}
              onChange={(e) => setStageId(e.target.value)}
              aria-label="Filter by stage"
              className="w-full px-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-slate-200 focus:outline-none focus:border-[#E63946]"
            >
              <option value="">All Salvage Stages</option>
              {stages
                .filter((s) => s.salvageTiers.length > 0)
                .map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.name}
                  </option>
                ))}
            </select>
          </div>

          <div className="md:col-span-2">
            <select
              value={category}
              onChange={(e) => setCategory(e.target.value)}
              aria-label="Filter by material category"
              className="w-full px-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-slate-200 focus:outline-none focus:border-[#E63946]"
            >
              {categories.map((c) => (
                <option key={c} value={c}>
                  {c === 'All' ? 'All Categories' : c}
                </option>
              ))}
            </select>
          </div>

          <div className="md:col-span-2">
            <select
              value={rankFilter}
              onChange={(e) => setRankFilter(e.target.value)}
              aria-label="Filter by rank"
              className="w-full px-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-slate-200 focus:outline-none focus:border-[#E63946]"
            >
              <option value="">Any Rank</option>
              {Array.from({ length: 15 }, (_, i) => i + 1).map((r) => (
                <option key={r} value={r}>
                  Rank {String(r).padStart(2, '0')}
                </option>
              ))}
            </select>
          </div>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-2 pt-2 border-t border-slate-800/80 text-xs">
          <div className="flex flex-wrap items-center gap-1.5">
            {SOURCE_TYPES.map((st) => (
              <button
                key={st}
                onClick={() => setSourceType(st)}
                className={`px-3 py-1 rounded-md font-semibold border cursor-pointer ${
                  sourceType === st
                    ? 'bg-[#E63946] text-white border-[#E63946]'
                    : 'bg-[#0D131C] text-slate-400 border-slate-800 hover:text-white'
                }`}
              >
                {st}
              </button>
            ))}
          </div>

          <div className="flex items-center gap-3">
            <button
              onClick={() => setFarmingOnly((v) => !v)}
              className={`inline-flex items-center gap-1.5 px-3 py-1 rounded-md font-semibold border cursor-pointer ${
                farmingOnly
                  ? 'bg-[#F2B705]/20 text-[#FCD34D] border-[#F2B705]/60'
                  : 'bg-[#0D131C] text-slate-300 border-slate-800 hover:border-slate-600'
              }`}
            >
              <BookmarkCheck className="w-3.5 h-3.5" />
              My Farming List ({farmingSet.size})
            </button>

            {hasFilters && (
              <button
                onClick={reset}
                className="inline-flex items-center gap-1 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 border border-slate-700 cursor-pointer"
              >
                <RotateCcw className="w-3 h-3" />
                Reset
              </button>
            )}
          </div>
        </div>
      </div>

      {/* Count */}
      <div className="text-xs text-slate-400 px-1">
        Showing <strong className="text-white font-mono-num">{filtered.length}</strong> of{' '}
        <strong className="text-white font-mono-num">{materials.length}</strong> materials
      </div>

      {/* Materials Grid */}
      <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-3.5">
        {filtered.map((mat) => {
          const isSaved = farmingSet.has(mat.id);
          // Group locations by stageId to keep card clean & scannable
          const locsByStage = new Map<string, { stageId: string; stageName: string; entries: string[] }>();
          for (const loc of mat.locations) {
            const cur = locsByStage.get(loc.stageId) || {
              stageId: loc.stageId,
              stageName: loc.stageName,
              entries: [],
            };
            const label = `${loc.tier} (${loc.node.replace('Point ', 'Pt ')})`;
            if (!cur.entries.includes(label)) cur.entries.push(label);
            locsByStage.set(loc.stageId, cur);
          }

          return (
            <div
              key={mat.id}
              className={`norn-card rounded-xl p-4 flex flex-col gap-3 ${
                isSaved ? 'border-[#F2B705]/55' : ''
              }`}
            >
              <div className="flex items-start justify-between gap-2">
                <div className="min-w-0">
                  <div className="flex flex-wrap items-center gap-1.5 mb-1">
                    <span
                      className={`text-[10px] font-semibold px-2 py-0.5 rounded border ${
                        MATERIAL_CAT_STYLE[mat.category] ||
                        'bg-slate-700/40 text-slate-300 border-slate-600'
                      }`}
                    >
                      {mat.category}
                    </span>
                    {mat.salePrice && (
                      <span className="font-mono-num text-[11px] text-amber-300/90">
                        {mat.salePrice.toLocaleString()} fc
                      </span>
                    )}
                  </div>
                  <h3 className="font-display text-lg font-bold text-white leading-snug">{mat.name}</h3>
                  {mat.jpName && <div className="text-[11px] text-slate-500">{mat.jpName}</div>}
                </div>

                <button
                  onClick={() => onToggleMaterial(mat.id)}
                  title={isSaved ? 'Remove from Farming List' : 'Pin to Farming List'}
                  className={`p-1.5 rounded-md border shrink-0 cursor-pointer transition-colors ${
                    isSaved
                      ? 'bg-[#F2B705]/20 text-[#FCD34D] border-[#F2B705]/55'
                      : 'bg-[#0D131C] text-slate-500 border-slate-800 hover:text-slate-200'
                  }`}
                >
                  {isSaved ? <BookmarkCheck className="w-4 h-4" /> : <Bookmark className="w-4 h-4" />}
                </button>
              </div>

              {/* Stage Salvage Locations */}
              {locsByStage.size > 0 && (() => {
                const stageArr = Array.from(locsByStage.values());
                const fastestId = getFastestSalvageStageId(stageArr.map((x) => x.stageId));
                // Sort fastest compact salvage map first
                stageArr.sort((a, b) => (a.stageId === fastestId ? -1 : b.stageId === fastestId ? 1 : 0));
                return (
                  <div className="space-y-1.5 border-t border-slate-800/80 pt-2.5">
                    <div className="flex items-center justify-between">
                      <span className="text-[10px] uppercase tracking-wider text-emerald-300 font-semibold">
                        Field Salvage Locations
                      </span>
                      <span className="text-[10px] text-slate-500">Abandon-keep works on all points</span>
                    </div>
                    <div className="space-y-1.5">
                      {stageArr.map((st) => {
                        const isFastest = st.stageId === fastestId && stageArr.length > 1;
                        return (
                          <button
                            key={st.stageId}
                            onClick={() => onSelectStage(st.stageId)}
                            className={`w-full text-left rounded-md px-2.5 py-1.5 transition-colors cursor-pointer border ${
                              isFastest
                                ? 'bg-emerald-500/10 hover:bg-emerald-500/16 border-emerald-500/45'
                                : 'bg-[#0E141D] hover:bg-[#192333] border-slate-800 hover:border-emerald-500/45'
                            }`}
                          >
                            <div className="flex items-center justify-between gap-1.5">
                              <div className="flex items-center gap-1.5 text-xs font-semibold text-sky-300">
                                <MapPin className="w-3 h-3 shrink-0" />
                                <span>{st.stageName}</span>
                              </div>
                              {isFastest && (
                                <span className="inline-flex items-center gap-0.5 text-[9px] font-mono-num font-bold uppercase px-1.5 py-0.2 rounded bg-emerald-500/20 text-emerald-300 border border-emerald-500/40">
                                  <Zap className="w-2.5 h-2.5" />
                                  Fastest Map
                                </span>
                              )}
                            </div>
                            <div className="font-mono-num text-[10px] text-slate-400 mt-0.5 leading-relaxed">
                              {st.entries.slice(0, 4).join(' · ')}
                              {st.entries.length > 4 ? ` +${st.entries.length - 4} more` : ''}
                            </div>
                          </button>
                        );
                      })}
                    </div>
                  </div>
                );
              })()}

              {/* Aragami Drop Sources + Direct Best Farm Mission */}
              {mat.aragamiSources.length > 0 && (() => {
                const firstSrc = mat.aragamiSources[0];
                const topFarm = firstSrc
                  ? computeBestFarmMissions(firstSrc.aragamiId, missions, aragamiById)[0]
                  : null;
                return (
                  <div className="space-y-2 border-t border-slate-800/80 pt-2.5">
                    <div className="text-[10px] uppercase tracking-wider text-rose-300 font-semibold">
                      Aragami Drop Sources
                    </div>
                    <div className="flex flex-wrap gap-1.5">
                      {mat.aragamiSources.map((src) => (
                        <button
                          key={src.aragamiId}
                          onClick={() => onSelectAragami(src.aragamiId)}
                          className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded bg-[#0E141D] hover:bg-[#1A2433] border border-slate-700 hover:border-[#E63946]/55 text-xs text-slate-200 cursor-pointer"
                        >
                          <Swords className="w-3 h-3 text-[#FF7A85]" />
                          <span>{src.aragamiName}</span>
                        </button>
                      ))}
                    </div>
                    {topFarm && (
                      <button
                        onClick={() => onSelectMission(topFarm.mission)}
                        className="w-full text-left rounded-md bg-emerald-500/10 hover:bg-emerald-500/18 border border-emerald-500/40 px-2.5 py-1.5 text-xs transition-colors cursor-pointer flex items-center justify-between gap-2"
                      >
                        <div className="min-w-0">
                          <span className="inline-flex items-center gap-1 text-[10px] font-mono-num font-bold text-emerald-300 mr-1.5">
                            <Zap className="w-3 h-3" />
                            BEST FARM:
                          </span>
                          <span className="font-semibold text-white truncate">
                            R{String(topFarm.mission.rank).padStart(2, '0')} · {topFarm.mission.name}
                          </span>
                        </div>
                        <span className="font-mono-num text-[10px] text-[#FCD34D] shrink-0">
                          {topFarm.fastTag}
                        </span>
                      </button>
                    )}
                  </div>
                );
              })()}
            </div>
          );
        })}
      </div>

      {filtered.length === 0 && (
        <div className="norn-panel rounded-xl p-10 text-center space-y-2">
          <p className="text-slate-300 font-medium">
            {farmingOnly && farmingSet.size === 0
              ? 'Your Farming List is empty — click the bookmark icon on any material to track it.'
              : 'No materials match your current filters.'}
          </p>
          <button onClick={reset} className="text-xs text-[#FF7A85] hover:underline font-semibold cursor-pointer">
            Reset material filters
          </button>
        </div>
      )}
    </div>
  );
};
