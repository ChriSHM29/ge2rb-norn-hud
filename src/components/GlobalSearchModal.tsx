import React, { useEffect, useMemo, useRef, useState } from 'react';
import { BookOpen, MapPin, Package, Search, Shield, Sparkles, Swords, X } from 'lucide-react';
import { Aragami, BloodArt, MaterialItem, Mission, Skill, Stage } from '../types';
import { ElementBadge } from './TacticalIcons';
import { AragamiPortrait } from './AragamiPortrait';

interface GlobalSearchModalProps {
  open: boolean;
  onClose: () => void;
  missions: Mission[];
  aragami: Aragami[];
  stages: Stage[];
  materials: MaterialItem[];
  bloodArts: BloodArt[];
  skills: Skill[];
  onSelectMission: (m: Mission) => void;
  onSelectAragami: (id: string) => void;
  onSelectStage: (id: string) => void;
  onJumpMaterials: () => void;
  onJumpBloodArts: () => void;
  onSelectSkill: (skillName: string) => void;
}

export const GlobalSearchModal: React.FC<GlobalSearchModalProps> = ({
  open,
  onClose,
  missions,
  aragami,
  stages,
  materials,
  bloodArts,
  skills,
  onSelectMission,
  onSelectAragami,
  onSelectStage,
  onJumpMaterials,
  onJumpBloodArts,
  onSelectSkill,
}) => {
  const [query, setQuery] = useState('');
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (open) {
      setQuery('');
      setTimeout(() => inputRef.current?.focus(), 20);
    }
  }, [open]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && open) onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, onClose]);

  const results = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) {
      return {
        aragami: aragami.slice(0, 4),
        missions: missions.slice(0, 4),
        stages: stages.slice(0, 3),
        materials: materials.slice(0, 4),
        bloodArts: bloodArts.slice(0, 3),
        skills: skills.filter((s) => s.kind === 'Compound').slice(0, 4),
      };
    }
    return {
      aragami: aragami
        .filter((a) =>
          `${a.name} ${a.jpName} ${a.itemPrefix.en} ${a.weaknesses.join(' ')}`.toLowerCase().includes(q)
        )
        .slice(0, 6),
      missions: missions
        .filter((m) =>
          `${m.name} ${m.field} ${m.category} ${m.phases.map((p) => p.rawTargets).join(' ')}`
            .toLowerCase()
            .includes(q)
        )
        .slice(0, 6),
      stages: stages
        .filter((s) => `${s.name} ${s.jpName} ${s.altNames.join(' ')}`.toLowerCase().includes(q))
        .slice(0, 5),
      materials: materials
        .filter((m) => `${m.name} ${m.jpName} ${m.category}`.toLowerCase().includes(q))
        .slice(0, 6),
      bloodArts: bloodArts
        .filter((b) => `${b.name} ${b.weapon} ${b.description}`.toLowerCase().includes(q))
        .slice(0, 4),
      skills: skills
        .filter((s) =>
          `${s.name} ${s.jpName} ${s.effect} ${s.subSkills.join(' ')} ${s.kind}`.toLowerCase().includes(q)
        )
        .slice(0, 6),
    };
  }, [query, aragami, missions, stages, materials, bloodArts, skills]);

  if (!open) return null;

  const totalHits =
    results.aragami.length +
    results.missions.length +
    results.stages.length +
    results.materials.length +
    results.bloodArts.length +
    results.skills.length;

  return (
    <div
      className="fixed inset-0 z-50 bg-black/75 backdrop-blur-xs flex items-start justify-center pt-[10vh] px-4"
      onClick={onClose}
    >
      <div
        className="w-full max-w-2xl rounded-xl bg-[#101620] border border-[#2D3C52] shadow-2xl overflow-hidden flex flex-col max-h-[76vh]"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center gap-3 px-4 py-3 border-b border-slate-800">
          <Search className="w-5 h-5 text-[#E63946] shrink-0" />
          <input
            ref={inputRef}
            type="text"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search any Mission, Aragami, Stage, Material, Blood Art, or Skill..."
            className="flex-1 bg-transparent text-white text-sm placeholder:text-slate-500 focus:outline-none"
          />
          <button
            onClick={onClose}
            className="p-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-300 cursor-pointer"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="overflow-y-auto p-3 space-y-4">
          {results.aragami.length > 0 && (
            <div>
              <div className="px-2 pb-1 text-[10px] font-display font-bold uppercase tracking-widest text-slate-400 flex items-center gap-1.5">
                <Shield className="w-3.5 h-3.5 text-[#E63946]" />
                Aragami
              </div>
              <div className="space-y-1">
                {results.aragami.map((a) => (
                  <button
                    key={a.id}
                    onClick={() => {
                      onSelectAragami(a.id);
                      onClose();
                    }}
                    className="w-full text-left px-2.5 py-2 rounded-lg hover:bg-[#192333] flex items-center justify-between gap-3 cursor-pointer"
                  >
                    <div className="flex items-center gap-2.5 min-w-0">
                      <AragamiPortrait aragami={a} size="xs" />
                      <div className="min-w-0">
                        <div className="text-sm font-semibold text-white truncate">{a.name}</div>
                        <div className="text-[11px] text-slate-400">{a.size} · {a.jpName}</div>
                      </div>
                    </div>
                    <div className="flex items-center gap-1 shrink-0">
                      {a.weaknesses.slice(0, 3).map((el) => (
                        <ElementBadge key={el} element={el} variant="weak" compact />
                      ))}
                    </div>
                  </button>
                ))}
              </div>
            </div>
          )}

          {results.missions.length > 0 && (
            <div>
              <div className="px-2 pb-1 text-[10px] font-display font-bold uppercase tracking-widest text-slate-400 flex items-center gap-1.5">
                <Swords className="w-3.5 h-3.5 text-sky-400" />
                Missions
              </div>
              <div className="space-y-1">
                {results.missions.map((m) => (
                  <button
                    key={m.id}
                    onClick={() => {
                      onSelectMission(m);
                      onClose();
                    }}
                    className="w-full text-left px-2.5 py-2 rounded-lg hover:bg-[#192333] flex items-center justify-between gap-2 cursor-pointer"
                  >
                    <div className="min-w-0">
                      <div className="text-sm font-semibold text-white truncate">
                        {m.rank && (
                          <span className="font-mono-num text-xs text-[#FF7A85] mr-2">
                            R{String(m.rank).padStart(2, '0')}
                          </span>
                        )}
                        {m.name}
                      </div>
                      <div className="text-[11px] text-slate-400 truncate">
                        {m.category} · {m.field} · {m.phases[0]?.rawTargets}
                      </div>
                    </div>
                  </button>
                ))}
              </div>
            </div>
          )}

          {results.stages.length > 0 && (
            <div>
              <div className="px-2 pb-1 text-[10px] font-display font-bold uppercase tracking-widest text-slate-400 flex items-center gap-1.5">
                <MapPin className="w-3.5 h-3.5 text-emerald-400" />
                Stages & Salvage Maps
              </div>
              <div className="space-y-1">
                {results.stages.map((s) => (
                  <button
                    key={s.id}
                    onClick={() => {
                      onSelectStage(s.id);
                      onClose();
                    }}
                    className="w-full text-left px-2.5 py-2 rounded-lg hover:bg-[#192333] flex items-center justify-between gap-2 cursor-pointer"
                  >
                    <div>
                      <div className="text-sm font-semibold text-white">{s.name}</div>
                      <div className="text-[11px] text-slate-400">
                        {s.jpName} · {s.region} · {s.missionCount} missions
                      </div>
                    </div>
                    {s.salvageTiers.length > 0 && (
                      <span className="text-[10px] font-semibold px-2 py-0.5 rounded bg-emerald-500/15 text-emerald-300 border border-emerald-500/40">
                        Salvage Map
                      </span>
                    )}
                  </button>
                ))}
              </div>
            </div>
          )}

          {results.materials.length > 0 && (
            <div>
              <div className="px-2 pb-1 text-[10px] font-display font-bold uppercase tracking-widest text-slate-400 flex items-center gap-1.5">
                <Package className="w-3.5 h-3.5 text-[#F2B705]" />
                Materials
              </div>
              <div className="space-y-1">
                {results.materials.map((mat) => (
                  <button
                    key={mat.id}
                    onClick={() => {
                      if (mat.locations[0]) {
                        onSelectStage(mat.locations[0].stageId);
                      } else if (mat.aragamiSources[0]) {
                        onSelectAragami(mat.aragamiSources[0].aragamiId);
                      } else {
                        onJumpMaterials();
                      }
                      onClose();
                    }}
                    className="w-full text-left px-2.5 py-2 rounded-lg hover:bg-[#192333] flex items-center justify-between gap-2 cursor-pointer"
                  >
                    <div className="min-w-0">
                      <div className="text-sm font-semibold text-white truncate">{mat.name}</div>
                      <div className="text-[11px] text-slate-400 truncate">
                        {mat.locations.length > 0
                          ? `Salvage: ${Array.from(new Set(mat.locations.map((l) => l.stageName))).join(', ')}`
                          : `Drop: ${mat.aragamiSources.map((a) => a.aragamiName).join(', ')}`}
                      </div>
                    </div>
                    <span className="text-[10px] text-slate-500 shrink-0">{mat.category}</span>
                  </button>
                ))}
              </div>
            </div>
          )}

          {results.bloodArts.length > 0 && (
            <div>
              <div className="px-2 pb-1 text-[10px] font-display font-bold uppercase tracking-widest text-slate-400 flex items-center gap-1.5">
                <Sparkles className="w-3.5 h-3.5 text-purple-400" />
                Blood Arts
              </div>
              <div className="space-y-1">
                {results.bloodArts.map((ba) => (
                  <button
                    key={ba.id}
                    onClick={() => {
                      onJumpBloodArts();
                      onClose();
                    }}
                    className="w-full text-left px-2.5 py-2 rounded-lg hover:bg-[#192333] cursor-pointer"
                  >
                    <div className="text-sm font-semibold text-white">
                      {ba.name}{' '}
                      <span className="text-xs font-normal text-slate-400">({ba.weapon})</span>
                    </div>
                    <div className="text-[11px] text-slate-400 truncate">{ba.description}</div>
                  </button>
                ))}
              </div>
            </div>
          )}

          {results.skills.length > 0 && (
            <div>
              <div className="px-2 pb-1 text-[10px] font-display font-bold uppercase tracking-widest text-slate-400 flex items-center gap-1.5">
                <BookOpen className="w-3.5 h-3.5 text-[#F2B705]" />
                Skills & Compound Skills
              </div>
              <div className="space-y-1">
                {results.skills.map((sk) => (
                  <button
                    key={sk.id}
                    onClick={() => {
                      onSelectSkill(sk.name);
                      onClose();
                    }}
                    className="w-full text-left px-2.5 py-2 rounded-lg hover:bg-[#192333] cursor-pointer"
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-sm font-semibold text-white">{sk.name}</span>
                      <span className="text-[10px] font-mono-num text-[#FCD34D]">
                        {sk.compoundTier || sk.kind}
                      </span>
                    </div>
                    <div className="text-[11px] text-slate-400 truncate">
                      {sk.subSkills.length > 0 ? sk.subSkills.join(' · ') : sk.effect}
                    </div>
                  </button>
                ))}
              </div>
            </div>
          )}

          {totalHits === 0 && (
            <div className="py-10 text-center text-sm text-slate-400">
              No NORN database records found for "{query}".
            </div>
          )}
        </div>
      </div>
    </div>
  );
};
