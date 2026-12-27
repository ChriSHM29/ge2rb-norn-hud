import React, { useEffect, useMemo, useState } from 'react';
import { ChevronDown, ChevronUp, Search, Sparkles } from 'lucide-react';
import { BloodArt, PhysicalType } from '../types';
import { PhysicalBadge } from '../components/TacticalIcons';

interface BloodArtsViewProps {
  bloodArts: BloodArt[];
  focusedArt?: BloodArt | null;
}

const WEAPONS = [
  'Short Blade',
  'Long Blade',
  'Buster Blade',
  'Boost Hammer',
  'Charge Spear',
  'Variant Scythe',
];

const WEAPON_PHYS: Record<string, PhysicalType[]> = {
  'Short Blade': ['Sunder', 'Pierce'],
  'Long Blade': ['Sunder'],
  'Buster Blade': ['Crush', 'Sunder'],
  'Boost Hammer': ['Crush'],
  'Charge Spear': ['Pierce'],
  'Variant Scythe': ['Sunder'],
};

export const BloodArtsView: React.FC<BloodArtsViewProps> = ({ bloodArts, focusedArt = null }) => {
  const [weapon, setWeapon] = useState(focusedArt?.weapon || 'Short Blade');
  const [search, setSearch] = useState('');
  const [expandedId, setExpandedId] = useState<string | null>(focusedArt?.id || null);

  useEffect(() => {
    if (focusedArt) {
      setWeapon(focusedArt.weapon);
      setExpandedId(focusedArt.id);
      setSearch('');
    }
  }, [focusedArt]);

  const countsByWeapon = useMemo(() => {
    const map: Record<string, number> = {};
    for (const ba of bloodArts) {
      map[ba.weapon] = (map[ba.weapon] || 0) + 1;
    }
    return map;
  }, [bloodArts]);

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return bloodArts.filter((ba) => {
      if (ba.weapon !== weapon) return false;
      if (q) {
        const hay = `${ba.name} ${ba.jpName} ${ba.attackSlot} ${ba.description}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [bloodArts, weapon, search]);

  return (
    <div className="space-y-4">
      {/* Weapon Class Tabs */}
      <div className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-6 gap-2">
        {WEAPONS.map((w) => {
          const active = weapon === w;
          return (
            <button
              key={w}
              onClick={() => {
                setWeapon(w);
                setExpandedId(null);
              }}
              className={`rounded-xl p-3 text-left border transition-all cursor-pointer ${
                active
                  ? 'bg-[#E63946]/18 border-[#E63946] shadow-[0_0_16px_rgba(230,57,70,0.22)]'
                  : 'bg-[#141B26] border-[#263245] hover:border-slate-500'
              }`}
            >
              <div className="font-display font-bold text-base text-white leading-tight">{w}</div>
              <div className="flex items-center justify-between gap-1 mt-1.5">
                <div className="flex gap-1">
                  {WEAPON_PHYS[w].map((pt) => (
                    <PhysicalBadge key={pt} type={pt} compact />
                  ))}
                </div>
                <span className="font-mono-num text-[11px] text-slate-400">{countsByWeapon[w] || 0}</span>
              </div>
            </button>
          );
        })}
      </div>

      {/* Search */}
      <div className="norn-panel rounded-xl p-3.5 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
        <div className="relative flex-1 max-w-md">
          <Search className="w-4 h-4 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
          <input
            type="text"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder={`Search ${weapon} Blood Arts, move slot, or effect...`}
            className="w-full pl-9 pr-3 py-1.5 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-white placeholder:text-slate-500 focus:outline-none focus:border-[#E63946]"
          />
        </div>
        <div className="text-xs text-slate-400">
          Showing <strong className="text-white font-mono-num">{filtered.length}</strong> {weapon} Blood Arts ·
          Click to view Rank I–IV Awakening & Blood Rage Pledges
        </div>
      </div>

      {/* Blood Arts Cards */}
      <div className="grid grid-cols-1 md:grid-cols-2 gap-3 items-start">
        {filtered.map((ba) => {
          const isOpen = expandedId === ba.id;
          return (
            <div key={ba.id} className="norn-card rounded-xl overflow-hidden flex flex-col">
              <button
                onClick={() => setExpandedId(isOpen ? null : ba.id)}
                className="w-full text-left p-4 flex items-start justify-between gap-3 cursor-pointer"
              >
                <div className="space-y-1.5 min-w-0">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="text-[10px] font-mono-num font-bold uppercase px-2 py-0.5 rounded bg-[#F2B705]/16 text-[#FCD34D] border border-[#F2B705]/40">
                      {ba.attackSlot}
                    </span>
                    <span className="text-[10px] font-mono-num text-slate-400">
                      {ba.ranks.length} Tiers
                    </span>
                  </div>
                  <h3 className="font-display text-lg font-bold text-white leading-tight flex items-center gap-1.5">
                    <Sparkles className="w-4 h-4 text-[#E63946] shrink-0" />
                    <span>{ba.name}</span>
                  </h3>
                  {ba.jpName && <div className="text-[11px] text-slate-500">{ba.jpName}</div>}
                  {ba.description && (
                    <p className="text-xs text-slate-300 leading-relaxed pt-0.5">{ba.description}</p>
                  )}
                </div>
                <span className="text-slate-400 shrink-0 mt-1">
                  {isOpen ? <ChevronUp className="w-4 h-4" /> : <ChevronDown className="w-4 h-4" />}
                </span>
              </button>

              {isOpen && ba.ranks.length > 0 && (
                <div className="border-t border-slate-800 bg-[#0D131C] p-3.5 space-y-2">
                  {ba.ranks.map((rk) => (
                    <div
                      key={rk.rank}
                      className="rounded-lg bg-[#141B26] border border-slate-800/90 p-2.5 text-xs space-y-1"
                    >
                      <div className="flex items-center justify-between">
                        <span className="font-mono-num font-bold text-[#FF7A85]">RANK {rk.rank}</span>
                        <span className="text-[11px] text-slate-400">{rk.label}</span>
                      </div>
                      {rk.unlockHint && (
                        <div className="text-[11px] text-sky-300">
                          <span className="text-slate-500 font-semibold">Awaken: </span>
                          {rk.unlockHint}
                        </div>
                      )}
                      {rk.pledge1 && (
                        <div className="text-[11px] text-amber-200/90">
                          <span className="text-slate-500 font-semibold">Pledge 1: </span>
                          {rk.pledge1}
                        </div>
                      )}
                      {rk.pledge2 && (
                        <div className="text-[11px] text-amber-200/90">
                          <span className="text-slate-500 font-semibold">Pledge 2: </span>
                          {rk.pledge2}
                        </div>
                      )}
                    </div>
                  ))}
                </div>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
};
