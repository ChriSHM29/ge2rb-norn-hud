import React, { useEffect, useMemo, useState } from 'react';
import {
  Bookmark,
  BookmarkCheck,
  ChevronRight,
  Map as MapIcon,
  Maximize2,
  Package,
  Search,
  Swords,
  X,
} from 'lucide-react';
import { Mission, Stage } from '../types';
import { CATEGORY_STYLE, MATERIAL_CAT_STYLE } from '../utils/tactical';

interface StagesViewProps {
  stages: Stage[];
  missions: Mission[];
  selectedStageId: string;
  onSelectStageId: (id: string) => void;
  farmingSet: Set<string>;
  onToggleMaterial: (id: string) => void;
  onSelectMission: (mission: Mission) => void;
}

export const StagesView: React.FC<StagesViewProps> = ({
  stages,
  missions,
  selectedStageId,
  onSelectStageId,
  farmingSet,
  onToggleMaterial,
  onSelectMission,
}) => {
  const activeStage = stages.find((s) => s.id === selectedStageId) || stages[0];
  const [tierIdx, setTierIdx] = useState(0);
  const [itemSearch, setItemSearch] = useState('');
  const [mapZoomOpen, setMapZoomOpen] = useState(false);

  useEffect(() => {
    setTierIdx(0);
    setItemSearch('');
  }, [activeStage?.id]);

  const stageMissions = useMemo(
    () =>
      missions.filter(
        (m) => m.fieldId === activeStage.id || m.phases.some((p) => p.fieldId === activeStage.id)
      ),
    [missions, activeStage.id]
  );

  const activeTier = activeStage.salvageTiers[tierIdx] || activeStage.salvageTiers[0] || null;

  const filteredNodes = useMemo(() => {
    if (!activeTier) return [];
    const q = itemSearch.trim().toLowerCase();
    if (!q) return activeTier.nodes;
    return activeTier.nodes
      .map((n) => ({
        ...n,
        items: n.items.filter(
          (it) =>
            it.name.toLowerCase().includes(q) ||
            it.jpName.toLowerCase().includes(q) ||
            it.category.toLowerCase().includes(q) ||
            n.node.toLowerCase().includes(q)
        ),
      }))
      .filter((n) => n.items.length > 0);
  }, [activeTier, itemSearch]);

  return (
    <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
      {/* Left Rail: Stage Selector */}
      <aside className="lg:col-span-4 xl:col-span-3 norn-panel rounded-xl p-3 space-y-1.5 lg:sticky lg:top-20 max-h-[82vh] overflow-y-auto">
        <div className="px-2 py-1.5 text-[11px] font-display font-bold uppercase tracking-widest text-slate-400 flex items-center justify-between">
          <span>Combat Stages ({stages.length})</span>
          <span className="text-emerald-400">9 Salvage Maps</span>
        </div>

        {stages.map((st) => {
          const isActive = st.id === activeStage.id;
          return (
            <button
              key={st.id}
              onClick={() => onSelectStageId(st.id)}
              className={`w-full text-left rounded-lg p-2 flex items-center gap-3 border transition-all cursor-pointer ${
                isActive
                  ? 'bg-[#E63946]/16 border-[#E63946]/70 shadow-[0_0_15px_rgba(230,57,70,0.18)]'
                  : 'bg-[#0E141D]/80 border-slate-800/80 hover:border-slate-600'
              }`}
            >
              {st.previewImage ? (
                <img
                  src={st.previewImage}
                  alt={st.name}
                  className="w-14 h-11 rounded object-cover border border-slate-700/70 shrink-0"
                />
              ) : (
                <div className="w-14 h-11 rounded bg-slate-800 flex items-center justify-center shrink-0">
                  <MapIcon className="w-5 h-5 text-slate-500" />
                </div>
              )}
              <div className="min-w-0 flex-1">
                <div className="font-display font-bold text-sm text-white truncate leading-tight">
                  {st.name}
                </div>
                <div className="text-[11px] text-slate-400 truncate">{st.jpName}</div>
                <div className="flex items-center gap-2 mt-0.5 text-[10px] font-mono-num">
                  <span className="text-sky-300">{st.missionCount} missions</span>
                  {st.salvageTiers.length > 0 && (
                    <span className="text-emerald-300">· Salvage</span>
                  )}
                </div>
              </div>
            </button>
          );
        })}
      </aside>

      {/* Main Stage Board */}
      <div className="lg:col-span-8 xl:col-span-9 space-y-5">
        {/* Stage Hero Banner */}
        <section className="norn-panel rounded-xl overflow-hidden">
          <div className="grid grid-cols-1 md:grid-cols-12">
            <div className="md:col-span-5 relative min-h-[190px] bg-[#0B0F15]">
              {activeStage.previewImage && (
                <img
                  src={activeStage.previewImage}
                  alt={activeStage.name}
                  className="w-full h-full object-cover"
                />
              )}
              <div className="absolute inset-0 bg-gradient-to-t md:bg-gradient-to-r from-transparent via-transparent to-[#131922]" />
              <span className="absolute top-3 left-3 text-[11px] font-semibold uppercase tracking-wider px-2.5 py-1 rounded bg-black/75 text-[#FCD34D] border border-[#F2B705]/45">
                {activeStage.region}
              </span>
            </div>

            <div className="md:col-span-7 p-5 flex flex-col justify-center space-y-2.5">
              <div>
                <h2 className="font-display text-3xl font-bold text-white tracking-wide leading-none">
                  {activeStage.name}
                </h2>
                <p className="text-xs text-slate-400 mt-1">
                  {activeStage.jpName}
                  {activeStage.altNames.length > 0 && (
                    <span className="ml-2 text-slate-500">
                      (Also known as: {activeStage.altNames.slice(0, 2).join(', ')})
                    </span>
                  )}
                </p>
              </div>
              <p className="text-sm text-slate-300 leading-relaxed">{activeStage.description}</p>
              <div className="flex flex-wrap gap-3 pt-1 text-xs font-mono-num">
                <span className="px-2.5 py-1 rounded bg-sky-500/15 text-sky-300 border border-sky-500/35">
                  {stageMissions.length} Missions Deployed Here
                </span>
                <span className="px-2.5 py-1 rounded bg-emerald-500/15 text-emerald-300 border border-emerald-500/35">
                  {activeStage.salvageTiers.length > 0
                    ? `${activeStage.salvageTiers.length} Rank Salvage Tiers`
                    : 'Arena / Boss Stage'}
                </span>
              </div>
            </div>
          </div>
        </section>

        {/* Salvage Map + Material Points per Rank */}
        {activeStage.salvageTiers.length > 0 ? (
          <section className="norn-panel rounded-xl p-5 space-y-4">
            <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
              <div>
                <h3 className="font-display text-xl font-bold text-white flex items-center gap-2">
                  <Package className="w-5 h-5 text-emerald-400" />
                  Stage Salvage Materials by Rank & Map Point
                </h3>
                <p className="text-xs text-slate-400 mt-0.5">
                  Match the numbered Point below to the numbered nodes on the tactical salvage map.
                </p>
              </div>

              <div className="relative w-full sm:w-64">
                <Search className="w-3.5 h-3.5 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
                <input
                  type="text"
                  value={itemSearch}
                  onChange={(e) => setItemSearch(e.target.value)}
                  placeholder="Filter material on this map..."
                  className="w-full pl-8 pr-3 py-1.5 rounded-lg bg-[#0D131C] border border-[#2A374C] text-xs text-white placeholder:text-slate-500 focus:outline-none focus:border-emerald-400"
                />
              </div>
            </div>

            {/* Difficulty Rank Tabs */}
            <div className="flex flex-wrap items-center gap-1.5 border-b border-slate-800 pb-3">
              {activeStage.salvageTiers.map((tier, idx) => (
                <button
                  key={tier.tier}
                  onClick={() => setTierIdx(idx)}
                  className={`font-mono-num px-3 py-1.5 rounded-md text-xs font-bold border transition-colors cursor-pointer ${
                    idx === tierIdx
                      ? 'bg-emerald-500/20 text-emerald-300 border-emerald-400/70'
                      : 'bg-[#0D131C] text-slate-400 border-slate-800 hover:text-white'
                  }`}
                >
                  {tier.tier}
                </button>
              ))}
            </div>

            <div className="grid grid-cols-1 xl:grid-cols-12 gap-5 items-start">
              {/* Tactical Numbered Map */}
              {activeStage.mapImage && (
                <div className="xl:col-span-5 rounded-xl bg-[#0B0F15] border border-slate-800 p-3 space-y-2">
                  <div className="flex items-center justify-between text-xs">
                    <span className="font-display font-bold uppercase tracking-wider text-slate-300">
                      Tactical Salvage Point Map
                    </span>
                    <button
                      onClick={() => setMapZoomOpen(true)}
                      className="inline-flex items-center gap-1 text-sky-300 hover:text-sky-200 cursor-pointer"
                    >
                      <Maximize2 className="w-3.5 h-3.5" />
                      Enlarge
                    </button>
                  </div>
                  <button
                    onClick={() => setMapZoomOpen(true)}
                    className="w-full overflow-hidden rounded-lg border border-slate-800 cursor-zoom-in block"
                  >
                    <img
                      src={activeStage.mapImage}
                      alt={`${activeStage.name} Salvage Map`}
                      className="w-full h-auto object-contain bg-black"
                    />
                  </button>
                </div>
              )}

              {/* Nodes Grid */}
              <div
                className={`${
                  activeStage.mapImage ? 'xl:col-span-7' : 'xl:col-span-12'
                } grid grid-cols-1 sm:grid-cols-2 gap-3`}
              >
                {filteredNodes.map((node) => (
                  <div
                    key={node.node}
                    className="rounded-lg bg-[#0E141D] border border-[#253143] p-3 space-y-2"
                  >
                    <div className="flex items-center justify-between border-b border-slate-800/80 pb-1.5">
                      <span className="font-mono-num text-xs font-bold text-[#FCD34D]">
                        {node.node}
                      </span>
                      <span className="font-mono-num text-[10px] text-slate-500">
                        {node.items.length} drops
                      </span>
                    </div>
                    <div className="space-y-1.5">
                      {node.items.map((item) => {
                        const isBookmarked = farmingSet.has(item.id);
                        return (
                          <div
                            key={item.id}
                            className="flex items-center justify-between gap-2 text-xs py-1 px-2 rounded bg-[#141B26]/80 hover:bg-[#1A2433] transition-colors"
                          >
                            <div className="min-w-0">
                              <div className="font-medium text-slate-100 truncate">{item.name}</div>
                              <div className="flex items-center gap-1.5 mt-0.5">
                                <span
                                  className={`text-[9px] px-1.5 py-0.2 rounded border ${
                                    MATERIAL_CAT_STYLE[item.category] ||
                                    'bg-slate-700/40 text-slate-300 border-slate-600'
                                  }`}
                                >
                                  {item.category}
                                </span>
                                <span className="font-mono-num text-[10px] text-slate-500">
                                  {item.salePrice} fc
                                </span>
                              </div>
                            </div>
                            <button
                              onClick={() => onToggleMaterial(item.id)}
                              title={isBookmarked ? 'Remove from Farming List' : 'Add to Farming List'}
                              className={`p-1 rounded shrink-0 cursor-pointer ${
                                isBookmarked
                                  ? 'text-[#F2B705]'
                                  : 'text-slate-600 hover:text-slate-300'
                              }`}
                            >
                              {isBookmarked ? (
                                <BookmarkCheck className="w-4 h-4" />
                              ) : (
                                <Bookmark className="w-4 h-4" />
                              )}
                            </button>
                          </div>
                        );
                      })}
                    </div>
                  </div>
                ))}

                {filteredNodes.length === 0 && (
                  <div className="col-span-full text-center py-8 text-xs text-slate-400">
                    No materials on {activeStage.name} ({activeTier?.tier}) match "{itemSearch}".
                  </div>
                )}
              </div>
            </div>
          </section>
        ) : (
          <section className="norn-panel rounded-xl p-5 text-sm text-slate-300">
            <strong className="text-white">{activeStage.name}</strong> is a special story / arena combat zone
            without fixed field-salvage nodes. Materials earned here come from Aragami devour/bond breaks and
            mission clear rewards.
          </section>
        )}

        {/* Missions on this Stage */}
        <section className="norn-panel rounded-xl p-5 space-y-3">
          <h3 className="font-display text-lg font-bold text-white flex items-center gap-2">
            <Swords className="w-4 h-4 text-[#E63946]" />
            Missions in {activeStage.name} ({stageMissions.length})
          </h3>
          <div className="grid grid-cols-1 md:grid-cols-2 gap-2 max-h-80 overflow-y-auto pr-1">
            {stageMissions.map((m) => (
              <button
                key={m.id}
                onClick={() => onSelectMission(m)}
                className="text-left rounded-lg bg-[#0E141D] hover:bg-[#192333] border border-slate-800 hover:border-[#E63946]/50 px-3 py-2.5 flex items-center justify-between gap-2 transition-colors cursor-pointer"
              >
                <div className="min-w-0">
                  <div className="flex items-center gap-1.5">
                    {m.rank && (
                      <span className="font-mono-num text-[10px] font-bold text-[#FF7A85]">
                        R{String(m.rank).padStart(2, '0')}
                      </span>
                    )}
                    <span
                      className={`text-[10px] px-1.5 py-0.2 rounded border ${
                        CATEGORY_STYLE[m.category] || 'bg-slate-700 text-slate-300 border-slate-600'
                      }`}
                    >
                      {m.category}
                    </span>
                    <span className="text-xs font-semibold text-white truncate">{m.name}</span>
                  </div>
                  <div className="text-[11px] text-slate-400 truncate mt-0.5">
                    {m.phases[0]?.rawTargets}
                  </div>
                </div>
                <ChevronRight className="w-4 h-4 text-slate-500 shrink-0" />
              </button>
            ))}
          </div>
        </section>
      </div>

      {/* Lightbox for Enlarged Salvage Map */}
      {mapZoomOpen && activeStage.mapImage && (
        <div
          className="fixed inset-0 z-50 bg-black/85 backdrop-blur-sm flex items-center justify-center p-4"
          onClick={() => setMapZoomOpen(false)}
        >
          <div
            className="relative max-w-4xl w-full bg-[#101620] border border-slate-700 rounded-xl p-4 space-y-3"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between">
              <h3 className="font-display text-xl font-bold text-white">
                {activeStage.name} — Salvage Node Map
              </h3>
              <button
                onClick={() => setMapZoomOpen(false)}
                className="p-1.5 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 cursor-pointer"
              >
                <X className="w-4 h-4" />
              </button>
            </div>
            <img
              src={activeStage.mapImage}
              alt={`${activeStage.name} Enlarged Salvage Map`}
              className="w-full max-h-[78vh] object-contain rounded-lg bg-black"
            />
          </div>
        </div>
      )}
    </div>
  );
};
