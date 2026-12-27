import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Check, Flame, GripHorizontal, Lock } from 'lucide-react';
import { MISSIONS } from '../data';
import { Aragami, Mission } from '../types';

interface LiveBondState {
  idx: number;
  label: string;
  hp: number;
  maxHp: number;
  pct: number;
  broken: boolean;
}

interface LiveStatusState {
  id: string;
  label: string;
  sec: number;
  pct: number;
}

interface LiveEnemyState {
  uid: number;
  ptr: number;
  dbId: number;
  name: string;
  rawName: string;
  aragamiId: string | null;
  size: Aragami['size'];
  hp: number;
  maxHp: number;
  hpPct: number;
  alive: boolean;
  lowHp: boolean;
  enraged: boolean;
  bonds: LiveBondState[];
  statuses?: LiveStatusState[];
  anyBondBroken: boolean;
  allBondsBroken: boolean;
}

interface LiveFieldState {
  inField: boolean;
  missionTimeLimitSec: number;
  survivalPhase: number;
  survivalTotal: number;
  enemies: LiveEnemyState[];
  aliveCount: number;
  totalCount: number;
}

interface HpBarTelemetry {
  activeMissionId: string;
  opacity: number;
  showSmallEnemies: boolean;
  hpBarMoveMode: boolean;
  field?: LiveFieldState;
}

const API_BASE =
  typeof window !== 'undefined' && window.location.port === '17420'
    ? ''
    : 'http://127.0.0.1:17420';

const WS_URL =
  typeof window !== 'undefined' && window.location.port === '17420'
    ? `ws://${window.location.host}/ws/telemetry`
    : 'ws://127.0.0.1:17420/ws/telemetry';

const PREVIEW_ENEMIES: LiveEnemyState[] = [
  {
    uid: 9901,
    ptr: 1,
    dbId: 1,
    name: 'Corrosive Hannibal',
    rawName: 'Corrosive Hannibal',
    aragamiId: 'corrosive-hannibal',
    size: 'Large',
    hp: 17920,
    maxHp: 28000,
    hpPct: 64.0,
    alive: true,
    lowHp: false,
    enraged: true,
    bonds: [
      { idx: 0, label: 'Head', hp: 0, maxHp: 3200, pct: 0, broken: true },
      { idx: 1, label: 'Scale', hp: 1368, maxHp: 3600, pct: 38.0, broken: false },
      { idx: 2, label: 'Gauntlet', hp: 2800, maxHp: 2800, pct: 100.0, broken: false },
    ],
    statuses: [{ id: 'hold', label: 'HOLD', sec: 5.2, pct: 74 }],
    anyBondBroken: true,
    allBondsBroken: false,
  },
  {
    uid: 9902,
    ptr: 2,
    dbId: 2,
    name: 'Aether',
    rawName: 'Aether',
    aragamiId: 'aether',
    size: 'Large',
    hp: 5280,
    maxHp: 24000,
    hpPct: 22.0,
    alive: true,
    lowHp: true,
    enraged: false,
    bonds: [
      { idx: 0, label: 'Head', hp: 1620, maxHp: 2700, pct: 60.0, broken: false },
      { idx: 1, label: 'Wing', hp: 0, maxHp: 2400, pct: 0, broken: true },
    ],
    statuses: [{ id: 'venom', label: 'VENOM', sec: 16.4, pct: 66 }],
    anyBondBroken: true,
    allBondsBroken: false,
  },
];

const STATUS_STYLE: Record<string, { chip: string; bar: string }> = {
  venom: { chip: 'bg-purple-500/24 text-purple-200', bar: '#C084FC' },
  hold: { chip: 'bg-yellow-400/22 text-yellow-200', bar: '#FACC15' },
  bind: { chip: 'bg-indigo-500/24 text-indigo-200', bar: '#818CF8' },
  def_down: { chip: 'bg-cyan-500/24 text-cyan-200', bar: '#22D3EE' },
  jammed: { chip: 'bg-teal-500/24 text-teal-200', bar: '#2DD4BF' },
};

function postHostMessage(payload: Record<string, unknown>) {
  try {
    window.chrome?.webview?.postMessage(JSON.stringify(payload));
  } catch {
    // Browser preview
  }
}

function formatCompactHp(n: number): string {
  if (n >= 100_000) return `${(n / 1000).toFixed(0)}k`;
  if (n >= 1_000) {
    const s = (n / 1000).toFixed(1);
    return `${s.endsWith('.0') ? s.slice(0, -2) : s}k`;
  }
  return String(Math.round(n));
}

function getHpPalette(hpPct: number, lowHp: boolean): {
  bar: string;
  text: string;
  rail: string;
  glow: string;
} {
  if (lowHp || hpPct <= 25) {
    return {
      bar: 'linear-gradient(90deg, #B91C1C 0%, #E63946 58%, #FB7185 100%)',
      text: 'text-rose-300',
      rail: '#E63946',
      glow: 'rgba(230, 57, 70, 0.34)',
    };
  }
  if (hpPct <= 50) {
    return {
      bar: 'linear-gradient(90deg, #B45309 0%, #F59E0B 60%, #FCD34D 100%)',
      text: 'text-amber-300',
      rail: '#F59E0B',
      glow: 'rgba(245, 158, 11, 0.28)',
    };
  }
  return {
    bar: 'linear-gradient(90deg, #047857 0%, #10B981 60%, #34D399 100%)',
    text: 'text-emerald-300',
    rail: '#34D399',
    glow: 'rgba(16, 185, 129, 0.24)',
  };
}

export const BossHpBarView: React.FC = () => {
  const [telemetry, setTelemetry] = useState<HpBarTelemetry>({
    activeMissionId: '',
    opacity: 0.94,
    showSmallEnemies: false,
    hpBarMoveMode: false,
    field: {
      inField: false,
      missionTimeLimitSec: 0,
      survivalPhase: 0,
      survivalTotal: 0,
      enemies: [],
      aliveCount: 0,
      totalCount: 0,
    },
  });

  const missionsById = useMemo(() => {
    const map: Record<string, Mission> = {};
    for (const m of MISSIONS) map[m.id] = m;
    return map;
  }, []);

  useEffect(() => {
    document.documentElement.classList.add('norn-overlay-mode');
    document.title = 'NORN HP // GE2:RB';
    return () => {
      document.documentElement.classList.remove('norn-overlay-mode');
    };
  }, []);

  useEffect(() => {
    let ws: WebSocket | null = null;
    let timer: number | null = null;
    let cancelled = false;

    const connect = () => {
      if (cancelled) return;
      try {
        ws = new WebSocket(WS_URL);
        ws.onmessage = (ev) => {
          try {
            const parsed = JSON.parse(ev.data);
            if (parsed.type === 'state' && parsed.data) {
              setTelemetry((prev) => ({ ...prev, ...parsed.data }));
            }
          } catch {
            // ignore
          }
        };
        ws.onclose = () => {
          if (!cancelled) timer = window.setTimeout(connect, 1500);
        };
        ws.onerror = () => ws?.close();
      } catch {
        timer = window.setTimeout(connect, 2000);
      }
    };

    connect();
    const syncState = async () => {
      try {
        const resp = await fetch(`${API_BASE}/api/state`, { cache: 'no-store' });
        if (resp.ok) {
          const data = await resp.json();
          if (!cancelled && data) {
            setTelemetry((prev) => ({ ...prev, ...data }));
          }
        }
      } catch {
        // ignore
      }
    };
    syncState();
    const pollTimer = window.setInterval(syncState, 2000);

    return () => {
      cancelled = true;
      if (timer) window.clearTimeout(timer);
      window.clearInterval(pollTimer);
      ws?.close();
    };
  }, []);

  const finishMoveMode = useCallback(async () => {
    setTelemetry((prev) => ({ ...prev, hpBarMoveMode: false }));
    postHostMessage({ type: 'set-hpbar-move', enabled: false });
    try {
      await fetch(`${API_BASE}/api/config`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ hpBarMoveMode: false }),
      });
    } catch {
      // ignore
    }
  }, []);

  const field = telemetry.field;
  const inField = Boolean(field?.inField);
  const moveMode = Boolean(telemetry.hpBarMoveMode);
  const activeMission = missionsById[telemetry.activeMissionId];
  const survivalPhase =
    activeMission?.isSurvival && inField && (field?.survivalPhase ?? 0) > 0
      ? field!.survivalPhase
      : 0;
  const survivalTotal =
    activeMission?.isSurvival && (field?.survivalTotal ?? 0) > 1
      ? field!.survivalTotal
      : activeMission?.phases.length || 0;

  const { displayed, isPreview, instanceTags } = useMemo(() => {
    const liveEnemies = field?.enemies || [];
    if (inField && liveEnemies.length > 0) {
      const alive = liveEnemies.filter((e) => e.alive);
      const hasMajor = alive.some((e) => e.size !== 'Small');
      const filtered =
        telemetry.showSmallEnemies || !hasMajor
          ? alive
          : alive.filter((e) => e.size !== 'Small');

      const totals: Record<string, number> = {};
      for (const e of filtered) totals[e.name] = (totals[e.name] || 0) + 1;
      const seen: Record<string, number> = {};
      const tags: Record<string, string> = {};
      for (const e of filtered) {
        seen[e.name] = (seen[e.name] || 0) + 1;
        if (totals[e.name] > 1) {
          tags[`${e.uid}-${e.ptr}`] = `#${seen[e.name]}`;
        }
      }
      return { displayed: filtered, isPreview: false, instanceTags: tags };
    }

    if (moveMode) {
      return {
        displayed: PREVIEW_ENEMIES,
        isPreview: true,
        instanceTags: {} as Record<string, string>,
      };
    }

    return {
      displayed: [] as LiveEnemyState[],
      isPreview: false,
      instanceTags: {} as Record<string, string>,
    };
  }, [field, inField, moveMode, telemetry.showSmallEnemies]);

  const shouldShow = moveMode || displayed.length > 0;

  useEffect(() => {
    const count = displayed.length;
    const rows = count <= 3 ? 1 : Math.ceil(count / 3);
    const hasFooter = displayed.some(
      (e) => (e.bonds?.length || 0) > 0 || (e.statuses?.length || 0) > 0
    );
    const desiredWidth = count <= 1 ? 436 : count === 2 ? 684 : 884;
    const baseRowH = hasFooter ? 86 : 62;
    const headerH = moveMode ? 38 : survivalPhase > 0 ? 24 : 8;
    const desiredHeight = Math.min(280, headerH + rows * baseRowH + 16);

    postHostMessage({
      type: 'hpbar-layout',
      visible: shouldShow,
      moveMode,
      width: desiredWidth,
      height: desiredHeight,
    });
  }, [shouldShow, moveMode, displayed, survivalPhase]);

  const handleDrag = (e: React.MouseEvent) => {
    if (!moveMode || e.button !== 0) return;
    if ((e.target as HTMLElement).closest('button')) return;
    postHostMessage({ type: 'drag' });
  };

  if (!shouldShow) {
    return <div className="h-screen w-screen bg-transparent" />;
  }

  const alpha = Math.max(0, Math.min(0.95, telemetry.opacity));
  const isGhostGlass = alpha < 0.16;
  const isGhostText = alpha < 0.30;
  const glassBg = `rgba(8, 11, 16, ${alpha.toFixed(2)})`;
  const textShadowCls = isGhostText
    ? 'norn-ghost-text'
    : '[text-shadow:0_1px_2px_rgba(0,0,0,0.85)]';
  const count = displayed.length;
  const isSolo = count === 1;
  const cardWidthCls = isSolo ? 'w-[404px]' : count === 2 ? 'w-[316px]' : 'w-[274px]';

  return (
    <div
      onMouseDown={handleDrag}
      className={`h-screen w-screen px-2 py-1 flex flex-col items-center justify-start select-none ${
        moveMode ? 'cursor-move' : 'pointer-events-none'
      }`}
    >
      <div
        className={`flex flex-col items-center gap-1.5 transition-all ${
          moveMode
            ? 'p-2 rounded-xl border border-dashed border-amber-400/75 bg-[#080B10]/55 shadow-[0_14px_38px_rgba(0,0,0,0.68)]'
            : ''
        }`}
      >
        {/* Reposition Handle Bar (Move Mode only) */}
        {moveMode && (
          <div className="w-full flex items-center justify-between gap-3 px-2.5 py-1 rounded-md bg-[#0C1119]/92 text-[10px] font-mono-num">
            <div className="flex items-center gap-1.5 text-amber-200 font-bold">
              <GripHorizontal className="w-3.5 h-3.5 text-amber-400 shrink-0" />
              <span>DRAG BOSS HP STRIP {isPreview ? '· PREVIEW' : '· LIVE'}</span>
            </div>
            <button
              onClick={finishMoveMode}
              className="px-2 py-0.5 rounded bg-emerald-500/22 hover:bg-emerald-500/35 text-emerald-200 font-bold inline-flex items-center gap-1 cursor-pointer transition-colors"
            >
              <Lock className="w-2.5 h-2.5" />
              Done
            </button>
          </div>
        )}

        {/* Quiet Survival Phase Pill */}
        {!moveMode && survivalPhase > 0 && (
          <div
            style={{ backgroundColor: `rgba(8, 11, 16, ${Math.min(0.85, alpha).toFixed(2)})` }}
            className={`px-2.5 py-0.5 rounded-full flex items-center gap-1.5 font-mono-num text-[10px] font-bold text-amber-300 tracking-wider ${textShadowCls} ${
              isGhostGlass ? '' : 'shadow-[0_4px_14px_rgba(0,0,0,0.55)]'
            }`}
          >
            <span className="w-1.5 h-1.5 rounded-full bg-amber-400 animate-pulse" />
            <span>
              PHASE {survivalPhase} / {survivalTotal}
            </span>
            {activeMission?.name && (
              <span className="text-slate-400 font-normal">· {activeMission.name}</span>
            )}
          </div>
        )}

        {/* Frameless Translucent Boss Cards Row */}
        <div className="flex flex-wrap items-start justify-center gap-2">
          {displayed.map((enemy) => {
            const key = `${enemy.uid}-${enemy.ptr}`;
            const tag = instanceTags[key];
            const palette = getHpPalette(enemy.hpPct, enemy.lowHp);
            const isEnraged = Boolean(enemy.enraged);
            const railColor = isEnraged ? '#E63946' : palette.rail;
            const hpCurStr = isSolo ? enemy.hp.toLocaleString('en-US') : formatCompactHp(enemy.hp);
            const hpMaxStr = isSolo ? enemy.maxHp.toLocaleString('en-US') : formatCompactHp(enemy.maxHp);

            return (
              <div
                key={key}
                style={{
                  backgroundColor: glassBg,
                  borderLeftColor: railColor,
                }}
                className={`${cardWidthCls} rounded-md border-l-[3px] px-3 py-1.5 space-y-1.5 ${textShadowCls} transition-colors ${
                  isEnraged
                    ? 'ring-1 ring-rose-500/45'
                    : isGhostGlass
                    ? ''
                    : 'ring-1 ring-white/[0.07] shadow-[0_10px_28px_rgba(0,0,0,0.72)]'
                }`}
              >
                {/* Row 1: Enemy Name + ENRGD + Smart HP Readout */}
                <div className="flex items-center justify-between gap-2">
                  <div className="flex items-center gap-1.5 min-w-0">
                    <span className="font-display font-bold text-[14px] text-[#F4F6F9] leading-none truncate">
                      {enemy.name}
                    </span>
                    {tag && (
                      <span className="font-mono-num text-[9px] font-bold px-1 rounded bg-white/10 text-slate-300 shrink-0">
                        {tag}
                      </span>
                    )}
                    {isEnraged && (
                      <span className="inline-flex items-center gap-0.5 px-1.5 py-0.2 rounded bg-rose-500/25 text-rose-200 font-mono-num text-[9px] font-bold tracking-wider animate-pulse shrink-0">
                        <Flame className="w-2.5 h-2.5 text-rose-300" />
                        ENRGD
                      </span>
                    )}
                  </div>

                  <div className="flex items-baseline gap-1.5 font-mono-num shrink-0 leading-none">
                    <span className="text-[10px] font-semibold text-slate-200">
                      {hpCurStr}
                      <span className="text-slate-500">/{hpMaxStr}</span>
                    </span>
                    <span className={`text-[11px] font-bold ${palette.text}`}>
                      {Math.round(enemy.hpPct)}%
                    </span>
                  </div>
                </div>

                {/* Row 2: Segmented Boss HP Bar with Subtle 25% / 50% / 75% Ticks */}
                <div
                  className={`relative h-[8px] w-full rounded-full overflow-hidden ${
                    isGhostText ? 'bg-black/82 ring-1 ring-black/75' : 'bg-black/70'
                  }`}
                >
                  <div
                    className="h-full rounded-full transition-all duration-150 relative"
                    style={{
                      width: `${Math.max(0, Math.min(100, enemy.hpPct))}%`,
                      background: palette.bar,
                      boxShadow: `0 0 10px ${palette.glow}`,
                    }}
                  >
                    <div className="absolute inset-x-0 top-0 h-[2px] bg-white/25 rounded-full" />
                  </div>
                  {/* Subtle 25% / 50% / 75% threshold tick marks */}
                  <div className="pointer-events-none absolute inset-0 flex justify-evenly">
                    <span className="w-px h-full bg-black/55" />
                    <span className="w-px h-full bg-black/65" />
                    <span className="w-px h-full bg-black/55" />
                  </div>
                </div>

                {/* Row 3: Active Status Timers + Quiet Borderless Bond Durability */}
                {((enemy.statuses && enemy.statuses.length > 0) || enemy.bonds.length > 0) && (
                  <div className="flex flex-wrap items-center gap-x-2 gap-y-1 font-mono-num text-[10px] leading-none pt-0.5">
                    {(enemy.statuses || []).map((st) => {
                      const style = STATUS_STYLE[st.id] || STATUS_STYLE.venom;
                      const secLabel =
                        st.sec >= 10 ? `${Math.round(st.sec)}s` : `${st.sec.toFixed(1)}s`;
                      return (
                        <span
                          key={`${key}-st-${st.id}`}
                          className={`relative overflow-hidden inline-flex items-center gap-1 px-1.5 py-0.5 rounded font-bold text-[9px] ${style.chip}`}
                        >
                          <span
                            className="pointer-events-none absolute inset-x-0 bottom-0 h-[2px] transition-all duration-150"
                            style={{
                              width: `${Math.max(4, Math.min(100, st.pct))}%`,
                              backgroundColor: style.bar,
                            }}
                          />
                          <span>{st.label}</span>
                          <span className="opacity-90">{secLabel}</span>
                        </span>
                      );
                    })}

                    {enemy.bonds.map((b) => {
                      const nearBreak = !b.broken && b.pct <= 45;
                      return (
                        <span
                          key={`${key}-b-${b.idx}`}
                          className={`inline-flex items-center gap-0.5 text-[10px] ${
                            b.broken
                              ? 'text-emerald-400/75 line-through'
                              : nearBreak
                              ? 'text-amber-300 font-bold'
                              : 'text-slate-400'
                          }`}
                        >
                          {b.broken && <Check className="w-2.5 h-2.5 text-emerald-400 shrink-0" />}
                          <span>{b.label}</span>
                          {!b.broken && (
                            <span className={nearBreak ? 'text-amber-200' : 'text-slate-300'}>
                              {Math.round(b.pct)}%
                            </span>
                          )}
                        </span>
                      );
                    })}
                  </div>
                )}
              </div>
            );
          })}
        </div>
      </div>
    </div>
  );
};
