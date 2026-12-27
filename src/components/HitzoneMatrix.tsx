import React, { useEffect, useState } from 'react';
import { Crosshair, Info } from 'lucide-react';
import { Aragami } from '../types';
import { formatHitzoneMultiplier, getHitzoneCellStyle } from '../utils/tactical';
import { ElementBadge, ElementIcon, PhysicalBadge, PhysicalIcon } from './TacticalIcons';

interface HitzoneMatrixProps {
  aragami: Aragami;
  allAragami: Aragami[];
  onSelectAragami: (id: string) => void;
}

export const HitzoneMatrix: React.FC<HitzoneMatrixProps> = ({
  aragami,
  allAragami,
  onSelectAragami,
}) => {
  const states = aragami.hitzoneStates || [];
  const [stateIdx, setStateIdx] = useState(0);

  useEffect(() => {
    setStateIdx(0);
  }, [aragami.id]);

  // 1. EXACT NUMERICAL PER-PART HITZONE HEATMAP (51 verified Aragami)
  if (states.length > 0) {
    const activeState = states[stateIdx] || states[0];

    const renderCell = (val: number | null, partName: string, label: string) => {
      const { cellClass, tierLabel } = getHitzoneCellStyle(val);
      const wikiDef = val !== null ? 100 - val : null;
      return (
        <td className="p-1 text-center">
          <div
            title={
              val !== null
                ? `${partName} · ${label}: ${val}% Damage Taken (${formatHitzoneMultiplier(
                    val
                  )} — ${tierLabel} · Wiki Defense ${wikiDef}%)`
                : 'No data'
            }
            className={`rounded border py-1 px-1 leading-tight font-mono-num transition-colors ${cellClass}`}
          >
            {val !== null ? (
              <>
                <div className="text-[11px]">{val}%</div>
                <div className="text-[9px] opacity-80">{formatHitzoneMultiplier(val)}</div>
              </>
            ) : (
              <div className="text-[11px] py-1">—</div>
            )}
          </div>
        </td>
      );
    };

    return (
      <section className="rounded-xl bg-[#141B26] border border-[#263245] p-4 space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div>
            <h3 className="font-display text-sm font-bold uppercase tracking-widest text-white flex items-center gap-1.5">
              <Crosshair className="w-4 h-4 text-[#E63946]" />
              Body Part Damage Matrix (Damage Taken % & Multiplier)
            </h3>
            <p className="text-[11px] text-slate-400 mt-0.5">
              Higher value = more damage dealt (converted from GE2RB part defense). Hover any cell for details.
            </p>
          </div>

          {/* State Tabs (Normal / Unbound / Enraged / Unbound-Enraged) */}
          {states.length > 1 && (
            <div className="flex flex-wrap items-center gap-1">
              {states.map((st, idx) => (
                <button
                  key={st.state}
                  onClick={() => setStateIdx(idx)}
                  className={`px-2.5 py-1 rounded text-[11px] font-semibold border cursor-pointer transition-colors ${
                    idx === stateIdx
                      ? 'bg-[#E63946] text-white border-[#E63946]'
                      : 'bg-[#0D131C] text-slate-400 border-slate-700 hover:text-white'
                  }`}
                >
                  {st.state}
                </button>
              ))}
            </div>
          )}
        </div>

        {/* Heatmap Legend */}
        <div className="flex flex-wrap items-center gap-2 text-[10px] font-mono-num">
          <span className="px-2 py-0.5 rounded border bg-[#E63946]/30 text-[#FFE58F] border-[#F2B705]/65 font-bold">
            ≥70% (x1.4–x2.0) CRIT
          </span>
          <span className="px-2 py-0.5 rounded border bg-emerald-500/20 text-emerald-200 border-emerald-500/45 font-semibold">
            50–69% (x1.0–x1.3) EFFECTIVE
          </span>
          <span className="px-2 py-0.5 rounded border bg-amber-500/12 text-amber-200/85 border-amber-500/25">
            30–49% (x0.6–x0.9) MODERATE
          </span>
          <span className="px-2 py-0.5 rounded border bg-[#0B1018] text-slate-500 border-slate-800">
            &lt;30% (≤x0.5) HARD / RESISTED
          </span>
        </div>

        {/* Matrix Table */}
        <div className="overflow-x-auto rounded-lg border border-slate-800/90 bg-[#0D131C]">
          <table className="w-full text-left border-collapse text-xs">
            <thead>
              <tr className="border-b border-slate-800 text-[10px] uppercase tracking-wider text-slate-400 bg-[#0A0F16]">
                <th rowSpan={2} className="py-2 px-3 font-semibold border-r border-slate-800/80 min-w-[125px]">
                  Body Part
                </th>
                <th colSpan={3} className="py-1.5 px-1 text-center font-bold text-rose-300 border-r border-slate-800/80">
                  Blade
                </th>
                <th colSpan={2} className="py-1.5 px-1 text-center font-bold text-sky-300 border-r border-slate-800/80">
                  Gun
                </th>
                <th colSpan={4} className="py-1.5 px-1 text-center font-bold text-amber-300">
                  Elemental
                </th>
              </tr>
              <tr className="border-b border-slate-800 text-[10px] text-slate-300 bg-[#0E1520]">
                <th className="py-1.5 px-1 text-center" title="Blade Slash (Sunder)">
                  <div className="inline-flex flex-col items-center gap-0.5">
                    <PhysicalIcon type="Sunder" className="w-3.5 h-3.5" />
                    <span className="text-[9px]">Slash</span>
                  </div>
                </th>
                <th className="py-1.5 px-1 text-center" title="Blade Crushing">
                  <div className="inline-flex flex-col items-center gap-0.5">
                    <PhysicalIcon type="Crush" className="w-3.5 h-3.5" />
                    <span className="text-[9px]">Crush</span>
                  </div>
                </th>
                <th className="py-1.5 px-1 text-center border-r border-slate-800/80" title="Blade Piercing">
                  <div className="inline-flex flex-col items-center gap-0.5">
                    <PhysicalIcon type="Pierce" className="w-3.5 h-3.5" />
                    <span className="text-[9px]">Pierce</span>
                  </div>
                </th>
                <th className="py-1.5 px-1 text-center" title="Gun Crushing (Blast / Radial)">
                  <div className="inline-flex flex-col items-center gap-0.5">
                    <PhysicalIcon type="Crush" className="w-3.5 h-3.5" />
                    <span className="text-[9px]">Crush</span>
                  </div>
                </th>
                <th className="py-1.5 px-1 text-center border-r border-slate-800/80" title="Gun Piercing (Sniper / Assault)">
                  <div className="inline-flex flex-col items-center gap-0.5">
                    <PhysicalIcon type="Pierce" className="w-3.5 h-3.5" />
                    <span className="text-[9px]">Pierce</span>
                  </div>
                </th>
                <th className="py-1.5 px-1 text-center" title="Blaze">
                  <ElementIcon element="Blaze" className="w-3.5 h-3.5 mx-auto" />
                </th>
                <th className="py-1.5 px-1 text-center" title="Freeze">
                  <ElementIcon element="Freeze" className="w-3.5 h-3.5 mx-auto" />
                </th>
                <th className="py-1.5 px-1 text-center" title="Spark">
                  <ElementIcon element="Spark" className="w-3.5 h-3.5 mx-auto" />
                </th>
                <th className="py-1.5 px-1 text-center" title="Divine">
                  <ElementIcon element="Divine" className="w-3.5 h-3.5 mx-auto" />
                </th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-800/60">
              {activeState.parts.map((row) => {
                const isBond = /unbound|bond/i.test(row.part);
                const cleanName = row.part.replace(/\s*\(Unbound\)/i, '').trim();
                return (
                  <tr key={row.part} className="hover:bg-white/[0.02]">
                    <td className="py-1.5 px-3 border-r border-slate-800/80 font-medium text-slate-200">
                      <div className="flex items-center gap-1.5 flex-wrap">
                        <span>{cleanName}</span>
                        {isBond && (
                          <span className="text-[9px] font-mono-num uppercase px-1 py-0.2 rounded bg-[#F2B705]/18 text-[#FCD34D] border border-[#F2B705]/40">
                            Bond
                          </span>
                        )}
                      </div>
                    </td>
                    {renderCell(row.bladeSunder, row.part, 'Blade Slash')}
                    {renderCell(row.bladeCrush, row.part, 'Blade Crush')}
                    {renderCell(row.bladePierce, row.part, 'Blade Pierce')}
                    {renderCell(row.gunCrush, row.part, 'Gun Crush')}
                    {renderCell(row.gunPierce, row.part, 'Gun Pierce')}
                    {renderCell(row.blaze, row.part, 'Blaze')}
                    {renderCell(row.freeze, row.part, 'Freeze')}
                    {renderCell(row.spark, row.part, 'Spark')}
                    {renderCell(row.divine, row.part, 'Divine')}
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </section>
    );
  }

  // 2. QUALITATIVE WEAKPOINT VIEW FOR VARIANTS WITHOUT DATAMINED NUMERIC TABLES (zero invented decimals!)
  const relatedWithNumeric = aragami.relatedSpecies
    .map((name) => allAragami.find((a) => a.name.toLowerCase() === name.toLowerCase()))
    .filter((a): a is Aragami => Boolean(a && a.id !== aragami.id && a.hitzoneStates && a.hitzoneStates.length > 0));

  return (
    <section className="rounded-xl bg-[#141B26] border border-[#263245] p-4 space-y-3">
      <div className="flex items-center justify-between gap-2">
        <h3 className="font-display text-sm font-bold uppercase tracking-widest text-white flex items-center gap-1.5">
          <Crosshair className="w-4 h-4 text-[#E63946]" />
          Body Part Susceptibility (Qualitative Reference)
        </h3>
        <span className="text-[10px] font-mono-num px-2 py-0.5 rounded bg-slate-800 text-slate-400 border border-slate-700">
          Verified Weakpoints
        </span>
      </div>

      <div className="rounded-lg border border-slate-800 bg-[#0D131C] overflow-hidden">
        <table className="w-full text-left border-collapse text-xs">
          <thead>
            <tr className="bg-[#0A0F16] border-b border-slate-800 text-[10px] uppercase tracking-wider text-slate-400">
              <th className="py-2 px-3">Target Body Part</th>
              <th className="py-2 px-3">Susceptible Physical Type</th>
              <th className="py-2 px-3">Elemental Weakness</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-slate-800/70">
            {aragami.weakpoints.map((wp, idx) => (
              <tr key={idx}>
                <td className="py-2 px-3 font-medium text-slate-200">{wp.part}</td>
                <td className="py-2 px-3">
                  <div className="flex flex-wrap gap-1">
                    {wp.types.map((pt) => (
                      <PhysicalBadge key={pt} type={pt} compact />
                    ))}
                  </div>
                </td>
                <td className="py-2 px-3">
                  <div className="flex flex-wrap gap-1">
                    {aragami.weaknesses.length > 0 ? (
                      aragami.weaknesses.map((el) => (
                        <ElementBadge key={el} element={el} variant="weak" compact />
                      ))
                    ) : (
                      <span className="text-slate-500">None</span>
                    )}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <div className="flex flex-wrap items-center justify-between gap-2 text-[11px] text-slate-400 bg-[#0D131C]/80 rounded-md px-3 py-2 border border-slate-800/80">
        <span className="inline-flex items-center gap-1.5">
          <Info className="w-3.5 h-3.5 text-sky-400 shrink-0" />
          Exact per-part % hitzone values are not published on the wiki for this Aragami — no estimated numbers fabricated.
        </span>
        {relatedWithNumeric.length > 0 && (
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="text-slate-500">Base species table:</span>
            {relatedWithNumeric.slice(0, 2).map((rel) => (
              <button
                key={rel.id}
                onClick={() => onSelectAragami(rel.id)}
                className="text-sky-300 hover:text-sky-200 font-semibold hover:underline cursor-pointer"
              >
                {rel.name} →
              </button>
            ))}
          </div>
        )}
      </div>
    </section>
  );
};
