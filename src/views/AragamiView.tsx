import React, { useMemo, useState } from 'react';
import { LayoutGrid, List, RotateCcw, Search } from 'lucide-react';
import { Aragami, ElementType, PhysicalType } from '../types';
import {
  ElementBadge,
  ElementIcon,
  PHYSICAL_META,
  PhysicalBadge,
  PhysicalIcon,
} from '../components/TacticalIcons';
import { AragamiPortrait } from '../components/AragamiPortrait';

interface AragamiViewProps {
  aragami: Aragami[];
  onSelectAragami: (id: string) => void;
}

const SIZES = ['All', 'Small', 'Medium', 'Large', 'God Arc Soldier'] as const;
const ELEMENTS: ElementType[] = ['Blaze', 'Freeze', 'Spark', 'Divine'];
const PHYS: PhysicalType[] = ['Sunder', 'Crush', 'Pierce'];
const TAGS = ['All', 'Psion', 'Deusphage', 'Fallen'] as const;

export const AragamiView: React.FC<AragamiViewProps> = ({ aragami, onSelectAragami }) => {
  const [search, setSearch] = useState('');
  const [size, setSize] = useState<string>('All');
  const [tag, setTag] = useState<string>('All');
  const [weakFilter, setWeakFilter] = useState<ElementType | 'All'>('All');
  const [atkFilter, setAtkFilter] = useState<ElementType | 'All'>('All');
  const [physFilter, setPhysFilter] = useState<PhysicalType | 'All'>('All');
  const [viewMode, setViewMode] = useState<'grid' | 'matrix'>('grid');

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return aragami.filter((a) => {
      if (size !== 'All' && a.size !== size) return false;
      if (tag !== 'All' && !a.tags.includes(tag)) return false;
      if (weakFilter !== 'All' && !a.weaknesses.includes(weakFilter)) return false;
      if (atkFilter !== 'All' && !a.attackElements.includes(atkFilter)) return false;
      if (physFilter !== 'All' && !a.physicalWeaknesses.includes(physFilter)) return false;
      if (q) {
        const hay = `${a.name} ${a.jpName} ${a.romaji} ${a.origin} ${a.itemPrefix.en} ${a.itemPrefix.jp} ${a.breakableParts.join(
          ' '
        )} ${a.drops.join(' ')}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [aragami, search, size, tag, weakFilter, atkFilter, physFilter]);

  const hasFilters =
    search !== '' ||
    size !== 'All' ||
    tag !== 'All' ||
    weakFilter !== 'All' ||
    atkFilter !== 'All' ||
    physFilter !== 'All';

  const reset = () => {
    setSearch('');
    setSize('All');
    setTag('All');
    setWeakFilter('All');
    setAtkFilter('All');
    setPhysFilter('All');
  };

  return (
    <div className="space-y-4">
      {/* Visual Element & Physical Color Key */}
      <div className="norn-panel rounded-xl px-4 py-3 flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-2 text-xs">
          <span className="font-display font-bold uppercase tracking-wider text-slate-400 mr-1">
            Elements:
          </span>
          {ELEMENTS.map((el) => (
            <ElementBadge key={el} element={el} variant="weak" />
          ))}
        </div>
        <div className="flex flex-wrap items-center gap-2 text-xs">
          <span className="font-display font-bold uppercase tracking-wider text-slate-400 mr-1">
            Physical Damage:
          </span>
          {PHYS.map((pt) => (
            <span key={pt} className="inline-flex items-center gap-1" title={PHYSICAL_META[pt].weapons}>
              <PhysicalBadge type={pt} />
            </span>
          ))}
        </div>
      </div>

      {/* Filter Console */}
      <div className="norn-panel rounded-xl p-4 space-y-3">
        <div className="flex flex-col md:flex-row gap-3">
          <div className="flex-1 relative">
            <Search className="w-4 h-4 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
            <input
              type="text"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search Aragami name, Japanese name, item prefix (e.g. Chimera, Simian), or breakable part..."
              className="w-full pl-9 pr-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-white placeholder:text-slate-500 focus:outline-none focus:border-[#E63946]"
            />
          </div>

          {/* Grid / Matrix Toggle */}
          <div className="inline-flex rounded-lg bg-[#0D131C] border border-[#2A374C] p-1 shrink-0 self-start">
            <button
              onClick={() => setViewMode('grid')}
              className={`inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-semibold cursor-pointer transition-colors ${
                viewMode === 'grid' ? 'bg-[#E63946] text-white' : 'text-slate-400 hover:text-white'
              }`}
            >
              <LayoutGrid className="w-3.5 h-3.5" />
              Visual Cards
            </button>
            <button
              onClick={() => setViewMode('matrix')}
              className={`inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-semibold cursor-pointer transition-colors ${
                viewMode === 'matrix' ? 'bg-[#E63946] text-white' : 'text-slate-400 hover:text-white'
              }`}
            >
              <List className="w-3.5 h-3.5" />
              Weakness Matrix
            </button>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-x-5 gap-y-2.5 pt-2 border-t border-slate-800/80 text-xs">
          {/* Size */}
          <div className="flex flex-wrap items-center gap-1">
            <span className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mr-1">Size:</span>
            {SIZES.map((s) => (
              <button
                key={s}
                onClick={() => setSize(s)}
                className={`px-2.5 py-1 rounded border font-semibold cursor-pointer ${
                  size === s
                    ? 'bg-[#E63946] text-white border-[#E63946]'
                    : 'bg-[#0D131C] text-slate-400 border-slate-800 hover:text-white'
                }`}
              >
                {s}
              </button>
            ))}
          </div>

          {/* Weak To */}
          <div className="flex flex-wrap items-center gap-1">
            <span className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mr-1">Weak To:</span>
            {ELEMENTS.map((el) => (
              <button
                key={el}
                onClick={() => setWeakFilter(weakFilter === el ? 'All' : el)}
                className={`inline-flex items-center gap-1 px-2 py-1 rounded border font-semibold cursor-pointer ${
                  weakFilter === el
                    ? 'bg-slate-700 text-white border-white/60'
                    : 'bg-[#0D131C] text-slate-400 border-slate-800 hover:text-white'
                }`}
              >
                <ElementIcon element={el} className="w-3.5 h-3.5" />
                {el}
              </button>
            ))}
          </div>

          {/* Physical Weakpoint */}
          <div className="flex flex-wrap items-center gap-1">
            <span className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mr-1">
              Physical:
            </span>
            {PHYS.map((pt) => (
              <button
                key={pt}
                onClick={() => setPhysFilter(physFilter === pt ? 'All' : pt)}
                className={`inline-flex items-center gap-1 px-2 py-1 rounded border font-semibold cursor-pointer ${
                  physFilter === pt
                    ? 'bg-slate-700 text-white border-white/60'
                    : 'bg-[#0D131C] text-slate-400 border-slate-800 hover:text-white'
                }`}
              >
                <PhysicalIcon type={pt} className="w-3.5 h-3.5" />
                {pt}
              </button>
            ))}
          </div>

          {/* Special Tags */}
          <div className="flex flex-wrap items-center gap-1">
            <span className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mr-1">Class:</span>
            {TAGS.map((t) => (
              <button
                key={t}
                onClick={() => setTag(t)}
                className={`px-2 py-1 rounded border font-semibold cursor-pointer ${
                  tag === t
                    ? 'bg-[#F2B705]/25 text-[#FCD34D] border-[#F2B705]/60'
                    : 'bg-[#0D131C] text-slate-400 border-slate-800 hover:text-white'
                }`}
              >
                {t}
              </button>
            ))}
          </div>

          {/* Attack Element */}
          <div className="flex flex-wrap items-center gap-1">
            <span className="text-[11px] uppercase tracking-wider text-slate-400 font-semibold mr-1">Attack:</span>
            {ELEMENTS.map((el) => (
              <button
                key={el}
                onClick={() => setAtkFilter(atkFilter === el ? 'All' : el)}
                className={`p-1 rounded border cursor-pointer ${
                  atkFilter === el
                    ? 'bg-slate-700 border-white/60'
                    : 'bg-[#0D131C] border-slate-800 opacity-70 hover:opacity-100'
                }`}
                title={`Filter by ${el} attacks`}
              >
                <ElementIcon element={el} className="w-3.5 h-3.5" />
              </button>
            ))}
          </div>

          {hasFilters && (
            <button
              onClick={reset}
              className="inline-flex items-center gap-1 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 border border-slate-700 cursor-pointer ml-auto"
            >
              <RotateCcw className="w-3 h-3" />
              Reset
            </button>
          )}
        </div>
      </div>

      {/* Count */}
      <div className="flex items-center justify-between text-xs text-slate-400 px-1">
        <span>
          Displaying <strong className="text-white font-mono-num">{filtered.length}</strong> of{' '}
          <strong className="text-white font-mono-num">{aragami.length}</strong> GE2RB Aragami
        </span>
        <span>Click any Aragami for full Weakpoints, Breakable Parts, Drops & Mission list</span>
      </div>

      {/* VISUAL CARDS VIEW */}
      {viewMode === 'grid' ? (
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4 gap-4">
          {filtered.map((ar) => (
            <button
              key={ar.id}
              onClick={() => onSelectAragami(ar.id)}
              className="norn-card rounded-xl overflow-hidden text-left flex flex-col cursor-pointer group"
            >
              <div className="relative">
                <AragamiPortrait aragami={ar} size="md" />
                <div className="absolute top-2.5 right-2.5 flex items-center gap-1">
                  {ar.minRank && (
                    <span className="font-mono-num text-[10px] font-bold px-1.5 py-0.5 rounded bg-black/75 text-slate-200 border border-slate-700/80 backdrop-blur-xs">
                      R{String(ar.minRank).padStart(2, '0')}+
                    </span>
                  )}
                  <span className="text-[10px] font-bold uppercase px-1.5 py-0.5 rounded bg-black/75 text-[#FF858F] border border-[#E63946]/45 backdrop-blur-xs">
                    {ar.size === 'God Arc Soldier' ? 'Soldier' : ar.size}
                  </span>
                </div>
                {ar.tags.length > 0 && (
                  <div className="absolute bottom-2 left-2.5 flex flex-wrap gap-1">
                    {ar.tags.map((t) => (
                      <span
                        key={t}
                        className="text-[10px] font-bold uppercase px-1.5 py-0.5 rounded bg-[#F2B705]/25 text-[#FDE047] border border-[#F2B705]/50 backdrop-blur-xs"
                      >
                        {t}
                      </span>
                    ))}
                  </div>
                )}
              </div>

              <div className="p-3.5 flex-1 flex flex-col gap-2.5">
                <div>
                  <h3 className="font-display text-lg font-bold text-white group-hover:text-[#FF7A85] transition-colors leading-tight">
                    {ar.name}
                  </h3>
                  <div className="flex items-center justify-between text-[11px] text-slate-400 mt-0.5">
                    <span className="truncate">{ar.jpName || ar.origin}</span>
                    {ar.itemPrefix.en && (
                      <span className="text-sky-300/90 font-medium truncate ml-2">
                        Prefix: {ar.itemPrefix.en}
                      </span>
                    )}
                  </div>
                </div>

                {/* Weaknesses */}
                <div className="space-y-1.5 pt-1 border-t border-slate-800/80">
                  <div className="flex items-center justify-between gap-2">
                    <span className="text-[10px] uppercase tracking-wider font-semibold text-emerald-300 shrink-0">
                      Weak
                    </span>
                    <div className="flex flex-wrap justify-end gap-1">
                      {ar.weaknesses.length > 0 ? (
                        ar.weaknesses.map((el) => (
                          <ElementBadge key={el} element={el} variant="weak" compact />
                        ))
                      ) : (
                        <span className="text-[11px] text-slate-500">None</span>
                      )}
                    </div>
                  </div>

                  {/* Attack */}
                  <div className="flex items-center justify-between gap-2">
                    <span className="text-[10px] uppercase tracking-wider font-semibold text-amber-300 shrink-0">
                      Attack
                    </span>
                    <div className="flex flex-wrap justify-end gap-1">
                      {ar.attackElements.map((el) => (
                        <ElementBadge key={el} element={el} variant="attack" compact />
                      ))}
                    </div>
                  </div>

                  {/* Physical Weaknesses */}
                  {ar.physicalWeaknesses.length > 0 && (
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-[10px] uppercase tracking-wider font-semibold text-slate-400 shrink-0">
                        Phys
                      </span>
                      <div className="flex flex-wrap justify-end gap-1">
                        {ar.physicalWeaknesses.map((pt) => (
                          <PhysicalBadge key={pt} type={pt} compact />
                        ))}
                      </div>
                    </div>
                  )}
                </div>

                {/* Breakable Parts footer */}
                {ar.breakableParts.length > 0 && (
                  <div className="mt-auto pt-2 border-t border-slate-800/70 text-[11px] text-slate-400 truncate">
                    <span className="text-slate-500 font-semibold">Bonds: </span>
                    {ar.breakableParts.join(', ')}
                  </div>
                )}
              </div>
            </button>
          ))}
        </div>
      ) : (
        /* COMPACT WEAKNESS MATRIX TABLE */
        <div className="norn-panel rounded-xl overflow-hidden">
          <div className="overflow-x-auto">
            <table className="w-full text-left border-collapse text-xs">
              <thead>
                <tr className="bg-[#0D131C] border-b border-[#263245] text-[11px] uppercase tracking-wider text-slate-400">
                  <th className="py-3 px-4 font-semibold">Aragami</th>
                  <th className="py-3 px-3 font-semibold">Size</th>
                  <th className="py-3 px-3 font-semibold text-emerald-300">Weak To</th>
                  <th className="py-3 px-3 font-semibold text-amber-300">Attack Element</th>
                  <th className="py-3 px-3 font-semibold">Resists</th>
                  <th className="py-3 px-3 font-semibold">Physical Weakpoints</th>
                  <th className="py-3 px-3 font-semibold">Breakable Bonds</th>
                  <th className="py-3 px-3 font-semibold">Item Prefix</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-800/70">
                {filtered.map((ar) => (
                  <tr
                    key={ar.id}
                    onClick={() => onSelectAragami(ar.id)}
                    className="hover:bg-[#192231] transition-colors cursor-pointer"
                  >
                    <td className="py-2.5 px-4">
                      <div className="flex items-center gap-2.5">
                        <AragamiPortrait aragami={ar} size="xs" />
                        <div>
                          <div className="font-display font-bold text-sm text-white">{ar.name}</div>
                          <div className="text-[11px] text-slate-400">{ar.jpName}</div>
                        </div>
                      </div>
                    </td>
                    <td className="py-2.5 px-3 text-slate-300 whitespace-nowrap">
                      {ar.size}
                      {ar.minRank && (
                        <div className="font-mono-num text-[10px] text-slate-500">Rank {ar.minRank}+</div>
                      )}
                    </td>
                    <td className="py-2.5 px-3">
                      <div className="flex flex-wrap gap-1">
                        {ar.weaknesses.length > 0 ? (
                          ar.weaknesses.map((el) => (
                            <ElementBadge key={el} element={el} variant="weak" compact />
                          ))
                        ) : (
                          <span className="text-slate-500">None</span>
                        )}
                      </div>
                    </td>
                    <td className="py-2.5 px-3">
                      <div className="flex flex-wrap gap-1">
                        {ar.attackElements.map((el) => (
                          <ElementBadge key={el} element={el} variant="attack" compact />
                        ))}
                      </div>
                    </td>
                    <td className="py-2.5 px-3">
                      <div className="flex flex-wrap gap-1">
                        {ar.resistances.length > 0 ? (
                          ar.resistances.map((el) => (
                            <ElementBadge key={el} element={el} variant="resist" compact />
                          ))
                        ) : (
                          <span className="text-slate-500">—</span>
                        )}
                      </div>
                    </td>
                    <td className="py-2.5 px-3">
                      <div className="flex flex-wrap gap-1">
                        {ar.physicalWeaknesses.map((pt) => (
                          <PhysicalBadge key={pt} type={pt} compact />
                        ))}
                      </div>
                    </td>
                    <td className="py-2.5 px-3 text-slate-300 max-w-[180px]">
                      {ar.breakableParts.length > 0 ? ar.breakableParts.join(', ') : '—'}
                    </td>
                    <td className="py-2.5 px-3 text-sky-300 max-w-[160px] break-words">
                      {ar.itemPrefix.en || '—'}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {filtered.length === 0 && (
        <div className="norn-panel rounded-xl p-10 text-center space-y-2">
          <p className="text-slate-300 font-medium">No Aragami match your filters.</p>
          <button onClick={reset} className="text-xs text-[#FF7A85] hover:underline font-semibold cursor-pointer">
            Reset all Aragami filters
          </button>
        </div>
      )}
    </div>
  );
};
