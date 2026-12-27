import React, { useEffect, useMemo, useState } from 'react';
import {
  ChevronDown,
  ChevronUp,
  Info,
  Layers,
  RotateCcw,
  Search,
  Sparkles,
  Zap,
} from 'lucide-react';
import { Skill } from '../types';

interface SkillsViewProps {
  skills: Skill[];
  initialSearch?: string;
}

const KINDS: ('All' | Skill['kind'])[] = ['All', 'Compound', 'Normal', 'Burst', 'Blood Rage'];

const KIND_STYLE: Record<Skill['kind'], string> = {
  Compound: 'bg-[#F2B705]/18 text-[#FCD34D] border-[#F2B705]/50',
  Normal: 'bg-sky-500/15 text-sky-300 border-sky-500/40',
  Burst: 'bg-purple-500/18 text-purple-300 border-purple-500/45',
  'Blood Rage': 'bg-[#E63946]/18 text-[#FF858F] border-[#E63946]/45',
};

export const SkillsView: React.FC<SkillsViewProps> = ({ skills, initialSearch = '' }) => {
  const [search, setSearch] = useState(initialSearch);
  const [kind, setKind] = useState<'All' | Skill['kind']>('All');
  const [category, setCategory] = useState('All');
  const [agaOpen, setAgaOpen] = useState(false);

  useEffect(() => {
    if (initialSearch) {
      setSearch(initialSearch);
      setKind('All');
      setCategory('All');
    }
  }, [initialSearch]);

  const kindCounts = useMemo(() => {
    const counts: Record<string, number> = { All: skills.length };
    for (const s of skills) {
      counts[s.kind] = (counts[s.kind] || 0) + 1;
    }
    return counts;
  }, [skills]);

  const categories = useMemo(() => {
    const set = new Set<string>();
    for (const s of skills) set.add(s.category);
    return ['All', ...Array.from(set).sort()];
  }, [skills]);

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return skills.filter((s) => {
      if (kind !== 'All' && s.kind !== kind) return false;
      if (category !== 'All' && s.category !== category) return false;
      if (q) {
        const hay = `${s.name} ${s.jpName} ${s.kind} ${s.category} ${s.effect} ${s.subSkills.join(' ')} ${s.offsetSkill}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [skills, search, kind, category]);

  const hasFilters = search !== '' || kind !== 'All' || category !== 'All';

  const reset = () => {
    setSearch('');
    setKind('All');
    setCategory('All');
  };

  return (
    <div className="space-y-4">
      {/* Collapsible Compact AGA & Skill Farming RNG Skewing Guide */}
      <section className="rounded-xl border border-[#F2B705]/35 bg-gradient-to-r from-[#171E2B] via-[#131922] to-[#1A171E] overflow-hidden">
        <button
          onClick={() => setAgaOpen((v) => !v)}
          className="w-full px-4 py-3 flex items-center justify-between gap-3 text-left hover:bg-white/[0.02] transition-colors cursor-pointer"
        >
          <div className="flex items-center gap-2.5 min-w-0">
            <Info className="w-4 h-4 text-[#F2B705] shrink-0" />
            <div className="min-w-0">
              <span className="font-display font-bold text-sm uppercase tracking-wider text-[#FCD34D]">
                Abandoned God Arc (AGA) Farming & RNG Skewing Guide
              </span>
              <span className="hidden md:inline text-xs text-slate-400 ml-2.5">
                Skills drop randomly — learn how Rank, Perilous Challenge, Weapon Type & NPCs control Lv.10 / +1 / Compound rolls
              </span>
            </div>
          </div>
          <span className="inline-flex items-center gap-1 text-xs text-slate-300 shrink-0 font-semibold">
            {agaOpen ? 'Hide' : 'How AGA RNG Works'}
            {agaOpen ? <ChevronUp className="w-4 h-4" /> : <ChevronDown className="w-4 h-4" />}
          </span>
        </button>

        {agaOpen && (
          <div className="px-4 pb-4 pt-1 border-t border-slate-800/80 grid grid-cols-1 md:grid-cols-2 lg:grid-cols-4 gap-3 text-xs">
            <div className="rounded-lg bg-[#0D131C] border border-slate-800 p-3 space-y-1">
              <div className="font-display font-bold text-sm text-white flex items-center gap-1.5">
                <Zap className="w-3.5 h-3.5 text-[#F2B705]" />
                1. Rank & Perilous Challenge
              </div>
              <p className="text-slate-300 leading-relaxed">
                Specific skill names are RNG and cannot be target-dropped from one monster, but{' '}
                <strong className="text-white">Rank 14–15</strong> and higher{' '}
                <strong className="text-white">Perilous Challenge (+1 to +99)</strong> levels directly raise skill
                levels toward <strong className="text-[#FCD34D]">Lv.10</strong>, increase{' '}
                <strong className="text-[#FCD34D]">+1 upgrade</strong> odds, and unlock Quad-Compound pools.
              </p>
            </div>

            <div className="rounded-lg bg-[#0D131C] border border-slate-800 p-3 space-y-1">
              <div className="font-display font-bold text-sm text-white flex items-center gap-1.5">
                <Layers className="w-3.5 h-3.5 text-sky-400" />
                2. Equipped God Arc Bias
              </div>
              <p className="text-slate-300 leading-relaxed">
                Dropped AGAs skew heavily toward the <strong className="text-white">Blade, Gun, and Shield classes</strong>{' '}
                you have equipped when clearing the mission. Equip the exact weapon type you want to upgrade, and use{' '}
                <strong className="text-white">Rebuild</strong> at the Terminal to convert junk AGAs into targeted parts.
              </p>
            </div>

            <div className="rounded-lg bg-[#0D131C] border border-slate-800 p-3 space-y-1">
              <div className="font-display font-bold text-sm text-white flex items-center gap-1.5">
                <Sparkles className="w-3.5 h-3.5 text-emerald-400" />
                3. Farming Support Skills
              </div>
              <p className="text-slate-300 leading-relaxed">
                Assign squad/support NPCs with <strong className="text-emerald-300">Abandoned God Arc</strong> (higher
                AGA drop rate), <strong className="text-emerald-300">Reward Slots</strong> (extra reward rolls per clear),
                and <strong className="text-emerald-300">Rare Item</strong> / <strong className="text-emerald-300">Salvage</strong>{' '}
                when running quick repeat clears.
              </p>
            </div>

            <div className="rounded-lg bg-[#0D131C] border border-slate-800 p-3 space-y-1">
              <div className="font-display font-bold text-sm text-white flex items-center gap-1.5">
                <Info className="w-3.5 h-3.5 text-purple-400" />
                4. Lv.10 Cap & Compound Stacking
              </div>
              <p className="text-slate-300 leading-relaxed">
                Most skills scale from <strong className="text-white">Lv.1 to Lv.10</strong> (binary skills like{' '}
                <em>Trigger Happy</em> or <em>Firm Stand</em> activate only at <strong className="text-white">Lv.10</strong>).
                Compound Skills pack 3–4 sub-skills into one slot and add their levels directly into matching sub-skills up to Lv.10.
              </p>
            </div>
          </div>
        )}
      </section>

      {/* Kind Pills */}
      <div className="flex flex-wrap items-center gap-1.5">
        {KINDS.map((k) => {
          const active = kind === k;
          const label = k === 'Burst' ? 'Burst [B]' : k === 'Compound' ? 'Compound Skills' : k;
          return (
            <button
              key={k}
              onClick={() => setKind(k)}
              className={`px-3 py-1.5 rounded-md text-xs font-semibold border transition-colors cursor-pointer flex items-center gap-1.5 ${
                active
                  ? 'bg-[#E63946] text-white border-[#E63946] shadow-[0_0_14px_rgba(230,57,70,0.3)]'
                  : 'bg-[#141B26] text-slate-300 border-[#263245] hover:border-slate-500 hover:text-white'
              }`}
            >
              <span>{label}</span>
              <span
                className={`font-mono-num text-[11px] px-1.5 py-0.2 rounded ${
                  active ? 'bg-black/25 text-white' : 'bg-slate-800 text-slate-400'
                }`}
              >
                {kindCounts[k] || 0}
              </span>
            </button>
          );
        })}
      </div>

      {/* Search & Category Bar */}
      <div className="norn-panel rounded-xl p-4 flex flex-col md:flex-row gap-3 items-stretch md:items-center">
        <div className="relative flex-1">
          <Search className="w-4 h-4 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
          <input
            type="text"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Search skill, Compound Skill, sub-skill (e.g. Frugal, Bombardier, Firm Stand, Burst)..."
            className="w-full pl-9 pr-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-white placeholder:text-slate-500 focus:outline-none focus:border-[#E63946]"
          />
        </div>

        <select
          value={category}
          onChange={(e) => setCategory(e.target.value)}
          aria-label="Filter by skill category"
          className="px-3 py-2 rounded-lg bg-[#0D131C] border border-[#2A374C] text-sm text-slate-200 focus:outline-none focus:border-[#E63946] md:w-64"
        >
          {categories.map((c) => (
            <option key={c} value={c}>
              {c === 'All' ? 'All Categories' : c}
            </option>
          ))}
        </select>

        {hasFilters && (
          <button
            onClick={reset}
            className="inline-flex items-center justify-center gap-1 px-3 py-2 rounded-lg bg-slate-800 hover:bg-slate-700 text-xs font-semibold text-slate-200 border border-slate-700 cursor-pointer shrink-0"
          >
            <RotateCcw className="w-3.5 h-3.5" />
            Reset
          </button>
        )}
      </div>

      {/* Count */}
      <div className="flex items-center justify-between text-xs text-slate-400 px-1">
        <span>
          Showing <strong className="text-white font-mono-num">{filtered.length}</strong> of{' '}
          <strong className="text-white font-mono-num">{skills.length}</strong> GE2RB skills
        </span>
        <span>Tip: Click any sub-skill pill inside a Compound Skill to look up its exact scaling</span>
      </div>

      {/* Skills Grid */}
      <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-3.5">
        {filtered.map((skill) => (
          <div
            key={skill.id}
            className={`norn-card rounded-xl p-4 flex flex-col gap-2.5 ${
              skill.kind === 'Compound' ? 'border-[#F2B705]/45' : ''
            }`}
          >
            <div className="flex items-start justify-between gap-2">
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-1.5 mb-1">
                  <span
                    className={`text-[10px] font-bold uppercase px-2 py-0.5 rounded border ${
                      KIND_STYLE[skill.kind]
                    }`}
                  >
                    {skill.compoundTier || (skill.kind === 'Burst' ? 'Burst [B]' : skill.kind)}
                  </span>
                  <span className="text-[10px] px-2 py-0.5 rounded bg-slate-800/90 text-slate-300 border border-slate-700/70">
                    {skill.category}
                  </span>
                </div>
                <h3 className="font-display text-lg font-bold text-white leading-snug">
                  {skill.name}
                </h3>
                {skill.jpName && <div className="text-[11px] text-slate-500">{skill.jpName}</div>}
              </div>

              {skill.levelRange && (
                <span className="font-mono-num text-[10px] font-semibold px-2 py-0.5 rounded bg-[#0D131C] border border-slate-700/80 text-slate-300 shrink-0">
                  {skill.levelRange}
                </span>
              )}
            </div>

            <p className="text-xs text-slate-300 leading-relaxed">{skill.effect}</p>

            {/* Compound Skill Constituent Sub-Skills */}
            {skill.subSkills.length > 0 && (
              <div className="pt-2 border-t border-slate-800/80 space-y-1.5">
                <div className="text-[10px] uppercase tracking-wider font-bold text-[#FCD34D]">
                  Activates {skill.subSkills.length} Sub-Skills
                </div>
                <div className="flex flex-wrap gap-1.5">
                  {skill.subSkills.map((sub) => (
                    <button
                      key={sub}
                      onClick={() => {
                        setKind('All');
                        setCategory('All');
                        setSearch(sub.replace(/^\[B\]\s*/, ''));
                      }}
                      title={`Search for ${sub}`}
                      className="text-[11px] font-medium px-2 py-0.5 rounded bg-[#0D131C] hover:bg-[#1A2535] border border-slate-700 hover:border-[#F2B705]/60 text-sky-200 cursor-pointer transition-colors"
                    >
                      {sub}
                    </button>
                  ))}
                </div>
              </div>
            )}

            {/* Offset Skill for Burst skills */}
            {skill.offsetSkill && (
              <div className="mt-auto pt-2 border-t border-slate-800/70 text-[11px] text-slate-400">
                <span className="text-slate-500 font-semibold">Offset by: </span>
                <span className="text-rose-300">{skill.offsetSkill}</span>
              </div>
            )}
          </div>
        ))}
      </div>

      {filtered.length === 0 && (
        <div className="norn-panel rounded-xl p-10 text-center space-y-2">
          <p className="text-slate-300 font-medium">No skills match your search.</p>
          <button onClick={reset} className="text-xs text-[#FF7A85] hover:underline font-semibold cursor-pointer">
            Reset skill filters
          </button>
        </div>
      )}
    </div>
  );
};
