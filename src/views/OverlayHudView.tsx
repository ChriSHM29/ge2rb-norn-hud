import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Activity,
  AlertTriangle,
  ChevronDown,
  ChevronUp,
  Compass,
  Crosshair,
  Flame,
  GripHorizontal,
  Lock,
  Maximize2,
  Minimize2,
  Move,
  Pin,
  PinOff,
  RefreshCw,
  RotateCcw,
  Search,
  Settings,
  Shield,
  Sparkles,
  Swords,
  Unlock,
  X,
} from 'lucide-react';
import { ARAGAMI_BY_ID, BLOOD_ARTS, MISSIONS } from '../data';
import { Aragami, ElementType, Mission } from '../types';
import {
  BLADE_WEAPON_MAP,
  BladeWeapon,
  GUN_WEAPON_MAP,
  GunWeapon,
  HitzoneStateMode,
  computeMissionLoadout,
  getFlagshipTarget,
  getWeaponHitGuideForAragami,
  recommendBloodArtForBlade,
} from '../utils/tactical';
import {
  ELEMENT_META,
  ElementBadge,
  ElementIcon,
  FenrirEmblem,
  PHYSICAL_META,
  PhysicalBadge,
} from '../components/TacticalIcons';

interface DpsMemberRow {
  slot: number;
  name: string;
  isLocal: boolean;
  color: string;
  totalDamage: number;
  bladeDamage: number;
  gunDamage: number;
  sharePct: number;
  dps: number;
  burstDps: number;
  hits: number;
  critRatePct: number;
  maxHit: number;
}

interface CombatDpsSnapshot {
  enabled: boolean;
  status: 'active' | 'idle' | 'disabled' | 'error';
  detail: string;
  inCombat: boolean;
  isLastHunt?: boolean;
  lastHuntMission?: string;
  elapsedSec: number;
  totalDamage: number;
  partyDps: number;
  members: DpsMemberRow[];
}

interface EquippedGearInfo {
  synced: boolean;
  bladeClass: Exclude<BladeWeapon, 'All'> | null;
  bladeName: string;
  bladeElements?: string[];
  gunClass: Exclude<GunWeapon, 'All'> | null;
  gunName: string;
  gunElements?: string[];
  shieldClass: string | null;
  shieldName: string;
}

interface LiveBondState {
  idx: number;
  label: string;
  hp: number;
  maxHp: number;
  pct: number;
  broken: boolean;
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
  flags?: number;
  bonds: LiveBondState[];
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

interface BridgeTelemetryState {
  activeMissionId: string;
  detectionSource: 'memory' | 'ocr' | 'manual' | 'standby';
  confidence: number;
  latencyMs: number;
  rawGameMissionId: number | null;
  rawGameTitle: string;
  gameRunning: boolean;
  gamePid: number | null;
  gameForeground: boolean;
  pinned: boolean;
  clickThrough: boolean;
  hpBarMoveMode: boolean;
  blade: Exclude<BladeWeapon, 'All'>;
  gun: Exclude<GunWeapon, 'All'>;
  autoEquip: boolean;
  autoCombatMode: boolean;
  showSmallEnemies: boolean;
  equipped?: EquippedGearInfo;
  field?: LiveFieldState;
  stateMode: HitzoneStateMode;
  opacity: number;
  compact: boolean;
  dpsEnabled: boolean;
  showDps: boolean;
  dpsOnly: boolean;
  combat?: CombatDpsSnapshot;
  statusText: string;
  updatedAt: number;
}

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (msg: string) => void;
        addEventListener: (event: string, listener: (ev: { data: unknown }) => void) => void;
        removeEventListener: (event: string, listener: (ev: { data: unknown }) => void) => void;
      };
    };
  }
}

const BLADE_OPTIONS = Object.keys(BLADE_WEAPON_MAP) as Exclude<BladeWeapon, 'All'>[];
const GUN_OPTIONS = Object.keys(GUN_WEAPON_MAP) as Exclude<GunWeapon, 'All'>[];
const STATE_OPTIONS: ('Normal' | 'Unbound' | 'Enraged')[] = ['Normal', 'Unbound', 'Enraged'];

interface TargetCardEntry {
  key: string;
  name: string;
  size: Aragami['size'];
  instanceTag?: string;
  aragami: Aragami | null;
  live: LiveEnemyState | null;
}

const API_BASE =
  typeof window !== 'undefined' && window.location.port === '17420'
    ? ''
    : 'http://127.0.0.1:17420';

const WS_URL =
  typeof window !== 'undefined' && window.location.port === '17420'
    ? `ws://${window.location.host}/ws/telemetry`
    : 'ws://127.0.0.1:17420/ws/telemetry';

function postHostMessage(payload: Record<string, unknown>) {
  try {
    window.chrome?.webview?.postMessage(JSON.stringify(payload));
  } catch {
    // Browser preview
  }
}

function formatCompactNum(n: number): string {
  if (n >= 1_000_000) return `${(n / 1_000_000).toFixed(2)}M`;
  if (n >= 10_000) return `${(n / 1_000).toFixed(1)}k`;
  return Math.round(n).toLocaleString('en-US');
}

function formatTimer(sec: number): string {
  const s = Math.max(0, Math.floor(sec));
  const mm = String(Math.floor(s / 60)).padStart(2, '0');
  const ss = String(s % 60).padStart(2, '0');
  return `${mm}:${ss}`;
}

function getEffectiveStateForLive(
  live: LiveEnemyState | null,
  fallback: HitzoneStateMode
): HitzoneStateMode {
  if (!live) return fallback;
  if (live.enraged && live.anyBondBroken) return 'Unbound-Enraged';
  if (live.enraged) return 'Enraged';
  if (live.anyBondBroken) return 'Unbound';
  return 'Normal';
}

/* ============================================================================
 * FRAMELESS RELINK-STYLE DPS METER
 * ========================================================================== */
const DpsMeterSection: React.FC<{
  combat?: CombatDpsSnapshot;
  compact: boolean;
  dpsOnly: boolean;
  clickThrough: boolean;
  ghostText: boolean;
  onReset: () => void;
  onToggleObserver: (next: boolean) => void;
  onToggleDpsOnly: () => void;
}> = ({
  combat,
  compact,
  dpsOnly,
  clickThrough,
  ghostText,
  onReset,
  onToggleObserver,
  onToggleDpsOnly,
}) => {
  if (!combat) return null;

  const isLive = combat.status === 'active';
  const isLastHunt = Boolean(combat.isLastHunt && combat.totalDamage > 0);
  const members = combat.members || [];
  const maxDmg = Math.max(1, ...members.map((m) => m.totalDamage));
  const subtleBtn = ghostText
    ? 'bg-black/55 hover:bg-black/75 text-slate-100'
    : 'bg-white/[0.06] hover:bg-white/[0.12] text-slate-300 hover:text-white';

  return (
    <div className="space-y-1.5">
      {/* Slim Header Line (Zero Box Border) */}
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-1.5 min-w-0">
          <span
            className={`w-1.5 h-1.5 rounded-full shrink-0 ${
              combat.inCombat
                ? 'bg-emerald-400 animate-pulse'
                : isLastHunt
                ? 'bg-amber-400'
                : isLive
                ? 'bg-sky-400'
                : combat.status === 'error'
                ? 'bg-rose-400'
                : 'bg-slate-500'
            }`}
          />
          <span className="font-display font-bold text-[11px] uppercase tracking-[0.14em] text-slate-200 whitespace-nowrap">
            DPS
          </span>
          {isLastHunt && (
            <span
              title={
                combat.lastHuntMission
                  ? `Frozen final parse from ${combat.lastHuntMission}`
                  : 'Frozen final parse from previous hunt'
              }
              className="px-1.5 py-0.2 rounded bg-amber-500/24 text-amber-200 font-mono-num text-[8px] font-bold tracking-wider uppercase whitespace-nowrap shrink-0"
            >
              LAST HUNT
            </span>
          )}
          <span className="font-mono-num text-[10px] text-slate-400 whitespace-nowrap">
            {formatTimer(combat.elapsedSec)}
          </span>
          {combat.totalDamage > 0 && (
            <span className="font-mono-num text-[10px] font-bold text-amber-300 whitespace-nowrap">
              {formatCompactNum(combat.totalDamage)} · {Math.round(combat.partyDps)}/s
            </span>
          )}
        </div>

        {!clickThrough && (
          <div className="flex items-center gap-1 shrink-0">
            <button
              onClick={onToggleDpsOnly}
              title={
                dpsOnly
                  ? 'Exit DPS-Only mode (show Where to Hit rows)'
                  : 'DPS-Only mode (keep only this sleek DPS meter + Boss HP Strip)'
              }
              className={`px-1.5 py-0.5 rounded text-[9px] font-mono-num font-bold cursor-pointer transition-colors ${
                dpsOnly ? 'bg-sky-500/35 text-sky-100' : subtleBtn
              }`}
            >
              {dpsOnly ? 'FULL' : 'ONLY'}
            </button>
            <button
              onClick={onReset}
              title="Reset combat DPS parse"
              className={`p-1 rounded cursor-pointer transition-colors ${subtleBtn}`}
            >
              <RotateCcw className="w-2.5 h-2.5" />
            </button>
            <button
              onClick={() => onToggleObserver(!combat.enabled)}
              title={
                combat.enabled
                  ? 'Pause observer (restores stock bytes)'
                  : 'Enable live per-character DPS observer'
              }
              className={`px-1.5 py-0.5 rounded text-[9px] font-mono-num font-bold cursor-pointer transition-colors ${
                combat.enabled
                  ? ghostText
                    ? 'bg-emerald-950/75 text-emerald-200'
                    : 'bg-emerald-500/20 text-emerald-300'
                  : subtleBtn
              }`}
            >
              {combat.enabled ? 'ON' : 'OFF'}
            </button>
          </div>
        )}
      </div>

      {/* Frameless Translucent Progress Bars */}
      <div className="space-y-1">
        {members.length === 0 ? (
          <div
            className={`px-2 py-1.5 rounded text-[10px] font-mono-num text-slate-400 flex items-center justify-between ${
              ghostText ? 'bg-black/40' : 'bg-white/[0.03]'
            }`}
          >
            <span>{combat.detail}</span>
            <span className="text-slate-500">Hit an Aragami</span>
          </div>
        ) : (
          members.map((m, idx) => {
            const barWidth =
              combat.totalDamage > 0 ? Math.max(4, (m.totalDamage / maxDmg) * 100) : 0;
            const bladePct =
              m.totalDamage > 0 ? Math.round((m.bladeDamage / m.totalDamage) * 100) : 0;
            return (
              <div
                key={m.slot}
                className={`relative rounded overflow-hidden ${
                  ghostText ? 'bg-black/42' : 'bg-white/[0.035]'
                }`}
              >
                <div
                  className="pointer-events-none absolute inset-y-0 left-0 transition-all duration-200"
                  style={{
                    width: `${barWidth}%`,
                    background: `linear-gradient(90deg, ${m.color}48 0%, ${m.color}26 78%, ${m.color}12 100%)`,
                    borderRight: barWidth > 0 ? `2px solid ${m.color}CC` : undefined,
                  }}
                />
                <div className="relative z-10 px-2 py-1 flex items-center justify-between gap-2">
                  <div className="flex items-center gap-1.5 min-w-0">
                    <span
                      className="font-mono-num text-[9px] font-bold w-3 text-center shrink-0"
                      style={{ color: m.color }}
                    >
                      {idx + 1}
                    </span>
                    <span className="font-display font-bold text-[12px] text-[#F4F6F9] truncate">
                      {m.name}
                    </span>
                    {m.isLocal && (
                      <span className="font-mono-num text-[8px] font-bold px-1 rounded bg-white/12 text-slate-200 shrink-0">
                        YOU
                      </span>
                    )}
                  </div>

                  <div className="flex items-center gap-2 font-mono-num shrink-0">
                    <span className="text-[11px] font-bold text-white">
                      {formatCompactNum(m.totalDamage)}
                    </span>
                    <span className="text-[10px] font-semibold text-amber-200 w-11 text-right">
                      {Math.round(m.dps)}/s
                    </span>
                    <span className="text-[9px] text-slate-300 w-8 text-right">
                      {m.sharePct.toFixed(0)}%
                    </span>
                  </div>
                </div>

                {!compact && m.hits > 0 && (
                  <div className="relative z-10 px-2 pb-1 -mt-0.5 flex items-center justify-between text-[9px] font-mono-num text-slate-400">
                    <span>
                      B:{bladePct}% · G:{100 - bladePct}% · Crit {m.critRatePct.toFixed(0)}%
                    </span>
                    <span>
                      Max {formatCompactNum(m.maxHit)} · {m.hits} hits
                    </span>
                  </div>
                )}
              </div>
            );
          })
        )}
      </div>
    </div>
  );
};

/* ============================================================================
 * FRAMELESS TARGET HITZONE ROW (2-Line Ultra-Tight Combat + Clean Prep Row)
 * ========================================================================== */
const TargetHitzoneRow: React.FC<{
  entry: TargetCardEntry;
  blade: Exclude<BladeWeapon, 'All'>;
  gun: Exclude<GunWeapon, 'All'>;
  fallbackState: HitzoneStateMode;
  compact: boolean;
}> = ({ entry, blade, gun, fallbackState, compact }) => {
  const { aragami, live } = entry;
  const effectiveState = getEffectiveStateForLive(live, fallbackState);
  const guide = aragami
    ? getWeaponHitGuideForAragami(aragami, blade, gun, effectiveState)
    : null;
  const isEnraged = Boolean(live?.enraged);
  const autoSwitched = Boolean(
    live &&
      guide &&
      guide.stateUsed.toLowerCase() !== 'normal' &&
      guide.stateUsed.toLowerCase() !== 'norm'
  );
  const railClass = isEnraged
    ? 'border-rose-500'
    : autoSwitched
    ? 'border-amber-400'
    : 'border-slate-500/60';

  // ---- ULTRA-TIGHT 2-LINE COMBAT ROW (~40% shorter!) ----
  if (compact) {
    const topBlades = guide?.bladeHits.slice(0, 2) || [];
    const topGun = guide?.gunHits[0] || null;
    return (
      <div
        className={`pl-2.5 py-1 border-l-2 ${railClass} ${
          isEnraged ? 'bg-rose-500/[0.08] rounded-r' : ''
        } space-y-0.5`}
      >
        {/* Line 1: Enemy Name + Live State + Element Micro-Icons */}
        <div className="flex items-center justify-between gap-1.5">
          <div className="flex items-center gap-1.5 min-w-0">
            <span className="font-display font-bold text-[13px] text-[#F4F6F9] leading-none truncate">
              {entry.name}
            </span>
            {entry.instanceTag && (
              <span className="font-mono-num text-[9px] font-bold px-1 rounded bg-white/10 text-slate-300 shrink-0">
                {entry.instanceTag}
              </span>
            )}
            {isEnraged ? (
              <span className="inline-flex items-center gap-0.5 font-mono-num text-[9px] font-bold text-rose-300 animate-pulse shrink-0">
                <Flame className="w-2.5 h-2.5" />
                ENRGD
              </span>
            ) : (
              autoSwitched &&
              guide && (
                <span className="font-mono-num text-[9px] font-bold text-amber-300 shrink-0">
                  {guide.stateUsed}
                </span>
              )
            )}
          </div>

          {aragami && aragami.weaknesses.length > 0 && (
            <div className="flex items-center gap-1 shrink-0">
              {aragami.weaknesses.slice(0, 3).map((w) => (
                <span
                  key={w}
                  title={`Weak to ${w}`}
                  className={`inline-flex items-center gap-0.5 text-[9px] font-mono-num font-bold ${ELEMENT_META[w].textWeak}`}
                >
                  <ElementIcon element={w} className="w-2.5 h-2.5" />
                  {ELEMENT_META[w].short}
                </span>
              ))}
            </div>
          )}
        </div>

        {/* Line 2: Combined Blade + Gun Weakpoints on ONE Clean Line */}
        {guide && (
          <div className="flex flex-wrap items-center gap-x-1.5 gap-y-0.5 font-mono-num text-[10px] leading-tight">
            {topBlades.length > 0 && (
              <span className="inline-flex items-center gap-1">
                <Swords className="w-2.5 h-2.5 text-amber-300 shrink-0" />
                {topBlades.map((h, i) => {
                  const crit = (h.dmgPct ?? 0) >= 70;
                  const eff = (h.dmgPct ?? 0) >= 50;
                  return (
                    <React.Fragment key={`${h.part}-${i}`}>
                      {i > 0 && <span className="text-slate-600">·</span>}
                      <span
                        className={
                          crit
                            ? 'text-[#FFE58F] font-bold'
                            : eff
                            ? 'text-emerald-300 font-semibold'
                            : 'text-slate-200'
                        }
                      >
                        {h.part}
                        {h.dmgPct !== null ? ` ${h.dmgPct}%` : ''}
                      </span>
                    </React.Fragment>
                  );
                })}
              </span>
            )}

            {topBlades.length > 0 && topGun && <span className="text-slate-600">|</span>}

            {topGun && (
              <span className="inline-flex items-center gap-1 text-sky-300">
                <Crosshair className="w-2.5 h-2.5 text-sky-400 shrink-0" />
                <span className={(topGun.dmgPct ?? 0) >= 70 ? 'font-bold text-sky-200' : ''}>
                  {topGun.part}
                  {topGun.dmgPct !== null ? ` ${topGun.dmgPct}%` : ''}
                </span>
              </span>
            )}
          </div>
        )}
      </div>
    );
  }

  // ---- CLEAN FRAMELESS PREP ROW ----
  return (
    <div
      className={`pl-2.5 py-1.5 border-l-2 ${railClass} ${
        isEnraged ? 'bg-rose-500/[0.08] rounded-r pr-2' : 'pr-1'
      } space-y-1`}
    >
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-1.5 min-w-0">
          <span className="font-display font-bold text-[14px] text-[#F4F6F9] leading-none truncate">
            {entry.name}
          </span>
          {entry.instanceTag && (
            <span className="font-mono-num text-[9px] font-bold px-1 rounded bg-white/10 text-slate-300 shrink-0">
              {entry.instanceTag}
            </span>
          )}
          {isEnraged && (
            <span className="inline-flex items-center gap-0.5 px-1 rounded bg-rose-500/25 text-rose-200 font-mono-num text-[9px] font-bold animate-pulse shrink-0">
              <Flame className="w-2.5 h-2.5" />
              ENRGD
            </span>
          )}
          {aragami && (
            <div className="flex items-center gap-1">
              {aragami.weaknesses.map((w) => (
                <ElementBadge key={w} element={w} variant="weak" compact />
              ))}
            </div>
          )}
        </div>

        {guide && (
          <span
            className={`font-mono-num text-[9px] shrink-0 ${
              autoSwitched
                ? isEnraged
                  ? 'text-rose-300 font-bold'
                  : 'text-amber-300 font-bold'
                : 'text-slate-500'
            }`}
          >
            {entry.size} · {guide.stateUsed}
          </span>
        )}
      </div>

      {guide?.note && <p className="text-[10px] text-slate-400">{guide.note}</p>}

      {/* Blade Hits */}
      {guide && guide.bladeHits.length > 0 && (
        <div className="flex items-start gap-2">
          <span className="font-mono-num text-[9px] font-bold text-amber-300/85 w-11 shrink-0 pt-0.5">
            BLADE
          </span>
          <div className="flex flex-wrap gap-1 flex-1">
            {guide.bladeHits.slice(0, 3).map((h, i) => {
              const crit = (h.dmgPct ?? 0) >= 70;
              const eff = (h.dmgPct ?? 0) >= 50;
              return (
                <span
                  key={`${h.part}-${i}`}
                  className={`font-mono-num text-[10px] px-1.5 py-0.2 rounded ${
                    crit
                      ? 'bg-[#E63946]/28 text-[#FFE58F] font-bold'
                      : eff
                      ? 'bg-emerald-500/18 text-emerald-200 font-semibold'
                      : 'bg-white/[0.06] text-slate-200'
                  }`}
                >
                  {h.part}{' '}
                  <span className="opacity-80">
                    {PHYSICAL_META[h.type].short}
                    {h.dmgPct !== null ? ` ${h.dmgPct}%` : ''}
                  </span>
                </span>
              );
            })}
          </div>
        </div>
      )}

      {/* Gun Hits */}
      {guide && guide.gunHits.length > 0 && (
        <div className="flex items-start gap-2">
          <span className="font-mono-num text-[9px] font-bold text-sky-300/85 w-11 shrink-0 pt-0.5">
            GUN
          </span>
          <div className="flex flex-wrap gap-1 flex-1">
            {guide.gunHits.slice(0, 2).map((h, i) => (
              <span
                key={`${h.part}-${i}`}
                className={`font-mono-num text-[10px] px-1.5 py-0.2 rounded ${
                  (h.dmgPct ?? 0) >= 70
                    ? 'bg-sky-500/22 text-sky-100 font-semibold'
                    : 'bg-white/[0.05] text-sky-200'
                }`}
              >
                {h.part}{' '}
                <span className="opacity-80">
                  {PHYSICAL_META[h.type].short}
                  {h.dmgPct !== null ? ` ${h.dmgPct}%` : ''}
                </span>
              </span>
            ))}
          </div>
        </div>
      )}

      {/* Avoid + Bonds quiet 1-liner in Lobby */}
      {((guide && guide.bladeAvoid.length > 0) ||
        (!live && aragami && aragami.breakableParts.length > 0)) && (
        <div className="flex flex-wrap items-center gap-x-3 gap-y-0.5 text-[10px] text-slate-400">
          {guide && guide.bladeAvoid.length > 0 && (
            <span className="truncate">
              <span className="font-mono-num text-[9px] text-slate-500 mr-1">AVOID</span>
              {guide.bladeAvoid.map((x) => `${x.part} ${x.dmgPct}%`).join(' · ')}
            </span>
          )}
          {!live && aragami && aragami.breakableParts.length > 0 && (
            <span className="text-amber-200/80 truncate">
              <span className="font-mono-num text-[9px] text-amber-400/70 mr-1">BONDS</span>
              {aragami.breakableParts.join(' · ')}
            </span>
          )}
        </div>
      )}
    </div>
  );
};

/* ============================================================================
 * FLAGSHIP CUT-IN STRIP (Angled Fenrir In-Game Style)
 * ========================================================================== */
const OverlayFlagshipStrip: React.FC<{ aragami: Aragami; extraCount: number }> = ({
  aragami,
  extraCount,
}) => {
  const candidates = [
    aragami.bannerImage,
    aragami.image,
    aragami.wikiBannerUrl,
    aragami.wikiImageUrl,
  ].filter((u): u is string => Boolean(u));

  const [idx, setIdx] = useState(0);
  useEffect(() => setIdx(0), [aragami.id]);

  const src = candidates[idx] || '';
  const primaryEl =
    aragami.attackElements.find((e) => e !== 'None') || aragami.weaknesses[0] || 'None';
  const elMeta = ELEMENT_META[primaryEl];

  return (
    <div
      className="relative h-[50px] w-[134px] shrink-0 overflow-hidden rounded-r bg-[#080B10]"
      style={{ clipPath: 'polygon(10px 0%, 100% 0%, 100% 100%, 0% 100%, 0% 72%)' }}
    >
      <div
        className="pointer-events-none absolute inset-y-0 left-0 w-[3px] z-20"
        style={{ background: `linear-gradient(180deg, #F2B705 0%, ${elMeta.color} 100%)` }}
      />
      {src ? (
        <img
          src={src}
          alt={aragami.name}
          referrerPolicy="no-referrer"
          onError={() => setIdx((i) => i + 1)}
          className="w-full h-full object-cover object-center"
        />
      ) : (
        <div
          className="w-full h-full flex flex-col items-start justify-start px-3 pt-1"
          style={{
            background: `linear-gradient(125deg, ${elMeta.color}28 0%, #0D141F 72%)`,
          }}
        >
          <span className="font-mono-num text-[8px] uppercase tracking-[0.16em] text-[#F2B705]/85">
            {aragami.size}
          </span>
        </div>
      )}
      <div
        className="pointer-events-none absolute inset-0 z-10"
        style={{
          background:
            'linear-gradient(to top, rgba(7,10,16,0.92) 0%, rgba(7,10,16,0.16) 58%, rgba(7,10,16,0.12) 100%)',
        }}
      />
      {extraCount > 0 && (
        <span className="absolute top-0.5 right-1 z-20 font-mono-num text-[9px] font-bold px-1 rounded bg-black/75 text-amber-300">
          +{extraCount}
        </span>
      )}
      <div className="absolute inset-x-0 bottom-0 z-20 px-2 py-0.5 flex items-center justify-between gap-1">
        <span className="font-display font-bold text-[11px] tracking-wide text-white truncate drop-shadow">
          {aragami.name}
        </span>
        <ElementIcon element={primaryEl} className="w-3 h-3 shrink-0" />
      </div>
    </div>
  );
};

/* ============================================================================
 * MAIN NORN HUD VIEW (Relink Frameless · Calm Drawer Prep · Tight 2-Line Combat)
 * ========================================================================== */
export const OverlayHudView: React.FC = () => {
  const defaultMission = useMemo(
    () => MISSIONS.find((m) => m.name.toLowerCase() === 'the comely fiend') || MISSIONS[0],
    []
  );

  const [telemetry, setTelemetry] = useState<BridgeTelemetryState>({
    activeMissionId: defaultMission.id,
    detectionSource: 'standby',
    confidence: 0,
    latencyMs: 0,
    rawGameMissionId: null,
    rawGameTitle: '',
    gameRunning: false,
    gamePid: null,
    gameForeground: false,
    pinned: false,
    clickThrough: false,
    hpBarMoveMode: false,
    blade: 'Short Blade',
    gun: 'Sniper',
    autoEquip: true,
    autoCombatMode: true,
    showSmallEnemies: false,
    stateMode: 'Normal',
    opacity: 0.92,
    compact: false,
    dpsEnabled: true,
    showDps: true,
    dpsOnly: false,
    statusText: 'Connecting to NORN Bridge...',
    updatedAt: Date.now() / 1000,
  });

  const [wsConnected, setWsConnected] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [gearOverrideOpen, setGearOverrideOpen] = useState(false);
  const [searchQuery, setSearchQuery] = useState('');
  const [syncing, setSyncing] = useState(false);
  const searchInputRef = useRef<HTMLInputElement>(null);

  const missionsById = useMemo(() => {
    const map: Record<string, Mission> = {};
    for (const m of MISSIONS) map[m.id] = m;
    return map;
  }, []);

  useEffect(() => {
    document.documentElement.classList.add('norn-overlay-mode');
    document.title = 'NORN HUD // GE2:RB';
    return () => {
      document.documentElement.classList.remove('norn-overlay-mode');
    };
  }, []);

  const updateConfig = useCallback(async (patch: Partial<BridgeTelemetryState>) => {
    setTelemetry((prev) => {
      const next = { ...prev, ...patch };
      if (typeof patch.compact === 'boolean' || typeof patch.dpsOnly === 'boolean') {
        postHostMessage({ type: 'set-layout', compact: next.compact, dpsOnly: next.dpsOnly });
      }
      return next;
    });
    if (typeof patch.opacity === 'number') {
      postHostMessage({ type: 'set-opacity', opacity: patch.opacity });
    }
    if (typeof patch.hpBarMoveMode === 'boolean') {
      postHostMessage({ type: 'set-hpbar-move', enabled: patch.hpBarMoveMode });
    }
    try {
      await fetch(`${API_BASE}/api/config`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(patch),
      });
    } catch {
      // Offline preview
    }
  }, []);

  const selectMissionManual = useCallback(async (missionId: string) => {
    setSearchOpen(false);
    setSearchQuery('');
    setTelemetry((prev) => ({
      ...prev,
      activeMissionId: missionId,
      detectionSource: 'manual',
    }));
    try {
      await fetch(`${API_BASE}/api/select-mission`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ missionId }),
      });
    } catch {
      // ignore
    }
  }, []);

  const triggerRescan = useCallback(async (ocrFallback = true) => {
    setSyncing(true);
    try {
      await fetch(`${API_BASE}/api/rescan`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ocrFallback }),
      });
    } catch {
      // ignore
    } finally {
      window.setTimeout(() => setSyncing(false), 320);
    }
  }, []);

  const resetDpsParse = useCallback(async () => {
    try {
      await fetch(`${API_BASE}/api/dps/reset`, { method: 'POST' });
    } catch {
      // ignore
    }
  }, []);

  const resetSafeDock = useCallback(() => {
    postHostMessage({ type: 'reset-positions' });
  }, []);

  // WebSocket live telemetry + 2s REST safety sync
  useEffect(() => {
    let ws: WebSocket | null = null;
    let timer: number | null = null;
    let cancelled = false;

    const connect = () => {
      if (cancelled) return;
      try {
        ws = new WebSocket(WS_URL);
        ws.onopen = () => setWsConnected(true);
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
          setWsConnected(false);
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

  // Listen to native WPF host hotkey messages (F8 / Shift+F8 / F9)
  useEffect(() => {
    const handler = (ev: { data: unknown }) => {
      try {
        const msg = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data;
        if (!msg || typeof msg !== 'object') return;
        const m = msg as Record<string, unknown>;
        if (m.type === 'clickthrough') {
          const locked = Boolean(m.locked);
          setTelemetry((prev) => ({ ...prev, clickThrough: locked }));
          updateConfig({ clickThrough: locked });
        } else if (m.type === 'toggle-compact') {
          setTelemetry((prev) => {
            const next = !prev.compact;
            updateConfig({ compact: next });
            return { ...prev, compact: next };
          });
        } else if (m.type === 'force-rescan') {
          triggerRescan(true);
        }
      } catch {
        // ignore
      }
    };
    window.chrome?.webview?.addEventListener('message', handler);
    return () => window.chrome?.webview?.removeEventListener('message', handler);
  }, [triggerRescan, updateConfig]);

  useEffect(() => {
    postHostMessage({ type: 'set-layout', compact: telemetry.compact, dpsOnly: telemetry.dpsOnly });
  }, [telemetry.compact, telemetry.dpsOnly]);

  useEffect(() => {
    if (searchOpen) {
      window.setTimeout(() => searchInputRef.current?.focus(), 40);
    }
  }, [searchOpen]);

  const activeMission = missionsById[telemetry.activeMissionId] || defaultMission;
  const field = telemetry.field;
  const inField = Boolean(field?.inField);
  const activeSurvivalPhase =
    activeMission.isSurvival && inField && (field?.survivalPhase ?? 0) > 0
      ? field!.survivalPhase
      : 0;
  const survivalTotal =
    activeMission.isSurvival && (field?.survivalTotal ?? 0) > 1
      ? field!.survivalTotal
      : activeMission.phases.length;

  const targets = useMemo(() => {
    let rawIds = activeMission.targetIds;
    if (
      activeSurvivalPhase > 0 &&
      activeMission.phases &&
      activeSurvivalPhase <= activeMission.phases.length
    ) {
      const phaseTargetIds = activeMission.phases[activeSurvivalPhase - 1]?.targetIds;
      if (phaseTargetIds && phaseTargetIds.length > 0) {
        rawIds = phaseTargetIds;
      }
    }
    const list = rawIds.map((id) => ARAGAMI_BY_ID[id]).filter(Boolean);
    const sizeOrder: Record<Aragami['size'], number> = {
      Large: 4,
      'God Arc Soldier': 3,
      Medium: 2,
      Small: 1,
    };
    return [...list].sort((a, b) => (sizeOrder[b.size] || 0) - (sizeOrder[a.size] || 0));
  }, [activeMission, activeSurvivalPhase]);

  const { visibleCards, hiddenSmallCount, defeatedCount, allDefeatedInField } = useMemo(() => {
    const liveEnemies = field?.enemies || [];
    if (inField && liveEnemies.length > 0) {
      const alive = liveEnemies.filter((e) => e.alive);
      const defeated = liveEnemies.length - alive.length;
      const hasMajor = alive.some((e) => e.size !== 'Small');
      const filtered =
        telemetry.showSmallEnemies || !hasMajor
          ? alive
          : alive.filter((e) => e.size !== 'Small');
      const hiddenSmall =
        hasMajor && !telemetry.showSmallEnemies ? alive.length - filtered.length : 0;

      const totalsByName: Record<string, number> = {};
      for (const e of filtered) totalsByName[e.name] = (totalsByName[e.name] || 0) + 1;
      const seenByName: Record<string, number> = {};

      const cards: TargetCardEntry[] = filtered.map((e) => {
        seenByName[e.name] = (seenByName[e.name] || 0) + 1;
        return {
          key: `live-${e.uid}-${e.ptr}`,
          name: e.name,
          size: e.size,
          instanceTag: totalsByName[e.name] > 1 ? `#${seenByName[e.name]}` : undefined,
          aragami: e.aragamiId ? ARAGAMI_BY_ID[e.aragamiId] || null : null,
          live: e,
        };
      });

      return {
        visibleCards: cards,
        hiddenSmallCount: hiddenSmall,
        defeatedCount: defeated,
        allDefeatedInField: alive.length === 0,
      };
    }

    const hasMajor = targets.some((a) => a.size !== 'Small');
    const filtered =
      telemetry.showSmallEnemies || !hasMajor
        ? targets
        : targets.filter((a) => a.size !== 'Small');
    const hiddenSmall =
      hasMajor && !telemetry.showSmallEnemies ? targets.length - filtered.length : 0;

    return {
      visibleCards: filtered.map((ar) => ({
        key: `static-${ar.id}`,
        name: ar.name,
        size: ar.size,
        aragami: ar,
        live: null,
      })),
      hiddenSmallCount: hiddenSmall,
      defeatedCount: 0,
      allDefeatedInField: false,
    };
  }, [field, inField, targets, telemetry.showSmallEnemies]);

  const flagship = useMemo(() => {
    if (activeSurvivalPhase > 0 && targets.length > 0) return targets[0];
    return getFlagshipTarget(activeMission, ARAGAMI_BY_ID);
  }, [activeMission, activeSurvivalPhase, targets]);

  const loadout = useMemo(() => computeMissionLoadout(activeMission, ARAGAMI_BY_ID), [activeMission]);
  const bladeArt = useMemo(
    () => recommendBloodArtForBlade(activeMission, telemetry.blade, ARAGAMI_BY_ID, BLOOD_ARTS),
    [activeMission, telemetry.blade]
  );

  // Prep-Mode Resisted Element Alert: warns if synced blade/gun element clashes with mission targets
  const resistedGearElements = useMemo(() => {
    if (!telemetry.autoEquip || !telemetry.equipped?.synced || targets.length === 0) return [];
    const majorTargets = targets.filter((t) => t.size !== 'Small');
    const checkTargets = majorTargets.length > 0 ? majorTargets : targets;

    const slotByEl: Record<string, Set<string>> = {};
    for (const el of telemetry.equipped.bladeElements || []) {
      if (!slotByEl[el]) slotByEl[el] = new Set();
      slotByEl[el].add('Blade');
    }
    for (const el of telemetry.equipped.gunElements || []) {
      if (!slotByEl[el]) slotByEl[el] = new Set();
      slotByEl[el].add('Gun');
    }

    const alerts: { element: ElementType; slots: string[]; resistedBy: string[] }[] = [];
    for (const [el, slotSet] of Object.entries(slotByEl)) {
      const resistedBy = checkTargets
        .filter((t) => t.resistances.includes(el as ElementType))
        .map((t) => t.name);
      if (resistedBy.length > 0) {
        alerts.push({
          element: el as ElementType,
          slots: Array.from(slotSet),
          resistedBy,
        });
      }
    }
    return alerts;
  }, [telemetry.autoEquip, telemetry.equipped, targets]);

  const searchResults = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    if (q.length < 2) return [];
    const hits: Mission[] = [];
    for (const m of MISSIONS) {
      const hitTitle = m.name.toLowerCase().includes(q);
      const hitEnemy = m.targetIds.some((tid) =>
        ARAGAMI_BY_ID[tid]?.name.toLowerCase().includes(q)
      );
      if (hitTitle || hitEnemy) {
        hits.push(m);
        if (hits.length >= 6) break;
      }
    }
    return hits;
  }, [searchQuery]);

  const statusMeta = useMemo(() => {
    if (telemetry.pinned) return { label: 'PINNED', dot: 'bg-amber-400', text: 'text-amber-300' };
    if (telemetry.detectionSource === 'memory') {
      return {
        label: inField ? 'FIELD' : 'MEM',
        dot: 'bg-emerald-400 animate-pulse',
        text: 'text-emerald-300',
      };
    }
    if (telemetry.detectionSource === 'ocr') {
      return { label: `OCR ${telemetry.confidence}%`, dot: 'bg-sky-400', text: 'text-sky-300' };
    }
    if (telemetry.gameRunning) return { label: 'LINKED', dot: 'bg-cyan-400', text: 'text-cyan-300' };
    return {
      label: wsConnected ? 'OFFLINE' : 'PREVIEW',
      dot: 'bg-slate-400',
      text: 'text-slate-400',
    };
  }, [telemetry, inField, wsConnected]);

  const handleHeaderDrag = (e: React.MouseEvent) => {
    if (e.button !== 0 || telemetry.clickThrough) return;
    if ((e.target as HTMLElement).closest('button, input, select')) return;
    postHostMessage({ type: 'drag' });
  };

  const shellAlpha = Math.max(0, Math.min(0.96, telemetry.opacity));
  const isGhostGlass = shellAlpha < 0.16;
  const isGhostText = shellAlpha < 0.30;
  // Direct linear glass opacity (0% = completely invisible background, pure crisp floating text/bars)
  const combatBg: React.CSSProperties = {
    backgroundColor: `rgba(8, 11, 16, ${shellAlpha.toFixed(2)})`,
  };
  const prepBg: React.CSSProperties = {
    backgroundColor: `rgba(8, 11, 16, ${shellAlpha.toFixed(2)})`,
  };
  const crispTextShadow = isGhostText
    ? 'norn-ghost-text'
    : '[text-shadow:0_1px_2px_rgba(0,0,0,0.85)]';
  const ghostBtnCls = isGhostText
    ? 'bg-black/55 hover:bg-black/75 text-slate-100'
    : 'bg-white/[0.07] hover:bg-white/[0.14] text-slate-200';

  const rankLabel = activeMission.rank ? `R${String(activeMission.rank).padStart(2, '0')}` : 'R--';
  const missionTitle = activeMission.number
    ? `${activeMission.number}. ${activeMission.name}`
    : activeMission.name;

  // =========================================================================
  // COMBAT MICRO-HUD (Relink Frameless: DPS on Top + Ultra-Tight 2-Line Rows)
  // =========================================================================
  if (telemetry.compact) {
    return (
      <div className="h-screen w-screen p-1.5 flex flex-col">
        <div
          style={combatBg}
          className={`flex flex-col max-h-full rounded-lg overflow-hidden transition-all ${crispTextShadow} ${
            telemetry.clickThrough
              ? 'ring-1 ring-amber-400/55'
              : isGhostGlass
              ? ''
              : 'ring-1 ring-white/[0.08] shadow-[0_14px_38px_rgba(0,0,0,0.72)]'
          }`}
        >
          {/* Quiet Draggable Micro-Bar */}
          <div
            onMouseDown={handleHeaderDrag}
            className="px-2.5 py-1.5 flex items-center justify-between gap-2 border-b border-white/10 cursor-move"
          >
            <div className="flex items-center gap-1.5 min-w-0">
              <span
                className={`w-1.5 h-1.5 rounded-full shrink-0 ${
                  inField ? 'bg-emerald-400 animate-pulse' : statusMeta.dot
                }`}
              />
              <span className="font-display font-bold text-[13px] tracking-wide text-[#F4F6F9] truncate">
                {missionTitle}
              </span>
              {activeSurvivalPhase > 0 ? (
                <span className="font-mono-num text-[9px] font-bold text-amber-300 shrink-0">
                  P{activeSurvivalPhase}/{survivalTotal}
                </span>
              ) : (
                <span className="font-mono-num text-[9px] text-slate-400 shrink-0">
                  {rankLabel}
                </span>
              )}
            </div>

            <div className="flex items-center gap-1 shrink-0">
              {telemetry.clickThrough ? (
                <span className="font-mono-num text-[9px] font-bold px-1.5 py-0.5 rounded bg-amber-500/20 text-amber-300">
                  LOCK F9
                </span>
              ) : (
                <>
                  <button
                    onClick={() => updateConfig({ hpBarMoveMode: !telemetry.hpBarMoveMode })}
                    title={
                      telemetry.hpBarMoveMode
                        ? 'Lock Boss HP Strip'
                        : 'Move Boss HP Strip'
                    }
                    className={`p-1 rounded cursor-pointer transition-colors ${
                      telemetry.hpBarMoveMode
                        ? 'bg-amber-500/35 text-amber-100'
                        : isGhostText
                        ? 'bg-black/50 hover:bg-black/75 text-slate-200 hover:text-amber-200'
                        : 'hover:bg-white/10 text-slate-400 hover:text-amber-200'
                    }`}
                  >
                    <Move className="w-3 h-3" />
                  </button>
                  <button
                    onClick={() => postHostMessage({ type: 'toggle-clickthrough' })}
                    title="Click-Through Lock (F9)"
                    className={`p-1 rounded cursor-pointer transition-colors ${
                      isGhostText
                        ? 'bg-black/50 hover:bg-black/75 text-amber-300'
                        : 'hover:bg-white/10 text-amber-300/90'
                    }`}
                  >
                    <Unlock className="w-3 h-3" />
                  </button>
                  <button
                    onClick={() => updateConfig({ compact: false })}
                    title="Expand to Prep HUD (F8)"
                    className={`px-1.5 py-0.5 rounded hover:bg-[#E63946]/55 text-[9px] font-mono-num font-bold inline-flex items-center gap-0.5 cursor-pointer transition-colors ${
                      isGhostText
                        ? 'bg-black/60 text-white'
                        : 'bg-white/[0.08] text-slate-200'
                    }`}
                  >
                    <Maximize2 className="w-2.5 h-2.5" />
                    F8
                  </button>
                </>
              )}
            </div>
          </div>

          {/* Frameless Body: DPS on Top + Ultra-Tight 2-Line Hitzone Rows */}
          <div className="p-2.5 space-y-2 overflow-y-auto overlay-scroll">
            {(telemetry.showDps || telemetry.dpsOnly) && (
              <DpsMeterSection
                combat={telemetry.combat}
                compact
                dpsOnly={telemetry.dpsOnly}
                clickThrough={telemetry.clickThrough}
                ghostText={isGhostText}
                onReset={resetDpsParse}
                onToggleObserver={(next) => updateConfig({ dpsEnabled: next })}
                onToggleDpsOnly={() =>
                  updateConfig({ dpsOnly: !telemetry.dpsOnly, showDps: true })
                }
              />
            )}

            {!telemetry.dpsOnly && (
              <div className="pt-1.5 border-t border-white/10 space-y-1.5">
                {/* Quiet Sub-Strip: Equipped Weapon + Small Mob Toggle */}
                <div className="flex items-center justify-between gap-2 text-[9px] font-mono-num text-slate-400">
                  <span className="truncate">
                    <span className="text-amber-300/90">{telemetry.blade}</span>
                    <span className="text-slate-600 mx-1">·</span>
                    <span className="text-sky-300/90">{telemetry.gun}</span>
                    {defeatedCount > 0 && (
                      <span className="text-emerald-400/80 ml-1.5">{defeatedCount} down</span>
                    )}
                  </span>
                  {!telemetry.clickThrough &&
                    (hiddenSmallCount > 0 || telemetry.showSmallEnemies) && (
                      <button
                        onClick={() =>
                          updateConfig({ showSmallEnemies: !telemetry.showSmallEnemies })
                        }
                        className={`px-1.5 py-0.2 rounded font-bold shrink-0 cursor-pointer transition-colors ${
                          telemetry.showSmallEnemies
                            ? 'bg-sky-500/32 text-sky-100'
                            : ghostBtnCls
                        }`}
                      >
                        {telemetry.showSmallEnemies ? 'All ON' : `+${hiddenSmallCount} Small`}
                      </button>
                    )}
                </div>

                {allDefeatedInField ? (
                  <div className="py-1.5 text-center font-mono-num text-[10px] font-bold text-emerald-300">
                    ALL TARGETS DEFEATED · {defeatedCount} DOWN
                  </div>
                ) : visibleCards.length === 0 ? (
                  <p className="text-[10px] text-slate-500 text-center py-2">
                    No Aragami targets linked.
                  </p>
                ) : (
                  <div className="space-y-1.5">
                    {visibleCards.map((entry) => (
                      <TargetHitzoneRow
                        key={entry.key}
                        entry={entry}
                        blade={telemetry.blade}
                        gun={telemetry.gun}
                        fallbackState={telemetry.stateMode}
                        compact
                      />
                    ))}
                  </div>
                )}
              </div>
            )}
          </div>
        </div>
      </div>
    );
  }

  // =========================================================================
  // PREP / LOBBY MODE (Relink Frameless + Calm Collapsible Drawer)
  // =========================================================================
  const hasActiveSetting = telemetry.hpBarMoveMode || telemetry.pinned || telemetry.clickThrough;

  return (
    <div className="h-screen w-screen p-1.5 flex flex-col">
      <div
        style={prepBg}
        className={`flex flex-col max-h-full rounded-xl overflow-hidden transition-all ${crispTextShadow} ${
          telemetry.clickThrough
            ? 'ring-1 ring-amber-400/55'
            : isGhostGlass
            ? ''
            : 'ring-1 ring-white/[0.08] shadow-[0_18px_48px_rgba(0,0,0,0.76)]'
        }`}
      >
        {/* 1. Quiet 4-Control Draggable Header */}
        <div
          onMouseDown={handleHeaderDrag}
          className="px-3 py-2 flex items-center justify-between gap-2 border-b border-white/10 cursor-move"
        >
          <div className="flex items-center gap-2 min-w-0">
            <FenrirEmblem className="w-5 h-5 shrink-0" />
            <span className="font-display font-bold text-[14px] tracking-wider text-[#F4F6F9] whitespace-nowrap">
              NORN HUD
            </span>
            <span
              title={telemetry.statusText}
              className={`inline-flex items-center gap-1.5 font-mono-num text-[10px] font-bold whitespace-nowrap ${statusMeta.text}`}
            >
              <span className={`w-1.5 h-1.5 rounded-full shrink-0 ${statusMeta.dot}`} />
              {statusMeta.label}
            </span>
          </div>

          <div className="flex items-center gap-1 shrink-0">
            <button
              onClick={() => {
                setSearchOpen((s) => !s);
                setSettingsOpen(false);
              }}
              title="Search missions or Aragami"
              className={`p-1.5 rounded transition-colors cursor-pointer ${
                searchOpen ? 'bg-[#E63946]/35 text-rose-100' : ghostBtnCls
              }`}
            >
              <Search className="w-3.5 h-3.5" />
            </button>

            <button
              onClick={() => {
                setSettingsOpen((s) => !s);
                setSearchOpen(false);
              }}
              title="Settings: Move HP Bar, Safe Dock, Auto-HUD, Pin, Rescan, Click-Through, Opacity"
              className={`p-1.5 rounded transition-colors cursor-pointer relative ${
                settingsOpen || hasActiveSetting ? 'bg-amber-500/30 text-amber-100' : ghostBtnCls
              }`}
            >
              <Settings className="w-3.5 h-3.5" />
              {hasActiveSetting && !settingsOpen && (
                <span className="absolute top-0.5 right-0.5 w-1.5 h-1.5 rounded-full bg-amber-400" />
              )}
            </button>

            <button
              onClick={() => updateConfig({ compact: true })}
              title="Switch to Combat Micro-HUD (F8)"
              className={`px-2 py-1 rounded text-[10px] font-mono-num font-bold inline-flex items-center gap-1 whitespace-nowrap cursor-pointer transition-colors ${ghostBtnCls}`}
            >
              <Minimize2 className="w-3 h-3" />
              F8
            </button>

            <button
              onClick={() => postHostMessage({ type: 'close' })}
              title="Close NORN HUD"
              className={`p-1.5 rounded hover:bg-[#E63946] hover:text-white transition-colors cursor-pointer ${
                isGhostText ? 'bg-black/50 text-slate-200' : 'text-slate-400'
              }`}
            >
              <X className="w-3.5 h-3.5" />
            </button>
          </div>
        </div>

        {/* Collapsible Calm Settings Drawer */}
        {settingsOpen && (
          <div
            className={`px-3 py-2.5 border-b border-white/10 space-y-2 text-[10px] font-mono-num ${
              isGhostText ? 'bg-black/60' : 'bg-white/[0.04]'
            }`}
          >
            <div className="flex flex-wrap gap-1.5">
              <button
                onClick={() => updateConfig({ hpBarMoveMode: !telemetry.hpBarMoveMode })}
                className={`px-2 py-1 rounded font-bold inline-flex items-center gap-1 cursor-pointer transition-colors ${
                  telemetry.hpBarMoveMode
                    ? 'bg-amber-500/35 text-amber-100'
                    : `${ghostBtnCls} text-amber-200`
                }`}
              >
                <Move className="w-3 h-3" />
                {telemetry.hpBarMoveMode ? 'Lock HP Bar' : 'Move HP Bar'}
              </button>

              <button
                onClick={resetSafeDock}
                title="Snap NORN HUD (Mid-Right below minimap) and Boss HP Strip (Bottom-Center) to GE2RB zero-collision zones"
                className={`px-2 py-1 rounded font-bold inline-flex items-center gap-1 cursor-pointer transition-colors ${ghostBtnCls} text-sky-200`}
              >
                <Compass className="w-3 h-3" />
                Safe Dock
              </button>

              <button
                onClick={() => updateConfig({ autoCombatMode: !telemetry.autoCombatMode })}
                className={`px-2 py-1 rounded font-bold cursor-pointer transition-colors ${
                  telemetry.autoCombatMode
                    ? 'bg-emerald-500/20 text-emerald-300'
                    : 'bg-white/[0.07] text-slate-400 hover:text-slate-200'
                }`}
              >
                Auto-HUD {telemetry.autoCombatMode ? 'ON' : 'OFF'}
              </button>

              <button
                onClick={() => updateConfig({ showDps: !telemetry.showDps })}
                className={`px-2 py-1 rounded font-bold inline-flex items-center gap-1 cursor-pointer transition-colors ${
                  telemetry.showDps
                    ? 'bg-emerald-500/20 text-emerald-300'
                    : 'bg-white/[0.07] text-slate-400 hover:text-slate-200'
                }`}
              >
                <Activity className="w-3 h-3" />
                DPS {telemetry.showDps ? 'ON' : 'OFF'}
              </button>

              <button
                onClick={() => updateConfig({ pinned: !telemetry.pinned })}
                className={`px-2 py-1 rounded font-bold inline-flex items-center gap-1 cursor-pointer transition-colors ${
                  telemetry.pinned
                    ? 'bg-amber-500/25 text-amber-200'
                    : 'bg-white/[0.07] text-slate-300 hover:text-white'
                }`}
              >
                {telemetry.pinned ? <PinOff className="w-3 h-3" /> : <Pin className="w-3 h-3" />}
                {telemetry.pinned ? 'Unpin' : 'Pin'}
              </button>

              <button
                onClick={() => triggerRescan(true)}
                className="px-2 py-1 rounded bg-white/[0.07] hover:bg-white/[0.14] text-slate-200 font-bold inline-flex items-center gap-1 cursor-pointer transition-colors"
              >
                <RefreshCw className={`w-3 h-3 ${syncing ? 'animate-spin text-sky-400' : ''}`} />
                Rescan
              </button>

              <button
                onClick={() => postHostMessage({ type: 'toggle-clickthrough' })}
                className={`px-2 py-1 rounded font-bold inline-flex items-center gap-1 cursor-pointer transition-colors ${
                  telemetry.clickThrough
                    ? 'bg-amber-500/30 text-amber-100'
                    : 'bg-white/[0.07] text-amber-300 hover:bg-white/[0.14]'
                }`}
              >
                {telemetry.clickThrough ? (
                  <Lock className="w-3 h-3" />
                ) : (
                  <Unlock className="w-3 h-3" />
                )}
                Lock F9
              </button>
            </div>

            <div className="flex items-center justify-between gap-3 pt-0.5 text-slate-400">
              <span>Glass Opacity</span>
              <input
                type="range"
                min={0}
                max={0.95}
                step={0.02}
                value={telemetry.opacity}
                onChange={(e) => updateConfig({ opacity: Number(e.target.value) })}
                className="flex-1 accent-[#E63946] cursor-pointer"
              />
              <span className="text-slate-200 w-8 text-right">
                {Math.round(telemetry.opacity * 100)}%
              </span>
            </div>
          </div>
        )}

        {/* Collapsible Manual Search Bar */}
        {searchOpen && (
          <div className="px-3 py-2 bg-white/[0.04] border-b border-white/10">
            <div className="relative">
              <Search className="w-3.5 h-3.5 text-[#E63946] absolute left-2.5 top-2" />
              <input
                ref={searchInputRef}
                value={searchQuery}
                onChange={(e) => setSearchQuery(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Escape') setSearchOpen(false);
                  if (e.key === 'Enter' && searchResults[0]) {
                    selectMissionManual(searchResults[0].id);
                  }
                }}
                placeholder="Search mission or Aragami..."
                className="w-full pl-8 pr-2.5 py-1.5 rounded bg-black/55 border border-white/12 focus:border-[#E63946] focus:outline-none text-xs text-white placeholder-slate-500"
              />
            </div>
            {searchResults.length > 0 && (
              <div className="mt-1.5 space-y-1 max-h-40 overflow-y-auto overlay-scroll">
                {searchResults.map((m) => (
                  <button
                    key={m.id}
                    onClick={() => selectMissionManual(m.id)}
                    className="w-full text-left px-2 py-1 rounded bg-white/[0.04] hover:bg-[#E63946]/25 flex items-center justify-between gap-2 text-xs cursor-pointer transition-colors"
                  >
                    <span className="text-slate-100 font-medium truncate">
                      <span className="font-mono-num text-[10px] text-sky-400 mr-1.5">
                        {m.rank ? `R${String(m.rank).padStart(2, '0')}` : 'R--'}
                      </span>
                      {m.name}
                    </span>
                    <span className="text-[10px] text-slate-400 shrink-0">{m.field}</span>
                  </button>
                ))}
              </div>
            )}
          </div>
        )}

        {/* 2. Single-Line Synced Gear Strip (Click to Expand Manual Override) */}
        <div className="border-b border-white/10">
          <button
            onClick={() => setGearOverrideOpen((o) => !o)}
            className="w-full px-3 py-1.5 flex items-center justify-between gap-2 hover:bg-white/[0.03] transition-colors cursor-pointer text-left"
          >
            <div className="flex items-center gap-1.5 min-w-0 truncate font-mono-num text-[10px]">
              <span
                className={`font-bold shrink-0 ${
                  telemetry.autoEquip && telemetry.equipped?.synced
                    ? 'text-emerald-400'
                    : telemetry.autoEquip
                    ? 'text-cyan-300'
                    : 'text-amber-300'
                }`}
              >
                {telemetry.autoEquip ? 'AUTO' : 'MAN'}
              </span>
              <span className="text-amber-300 truncate">
                {telemetry.autoEquip && telemetry.equipped?.bladeName
                  ? telemetry.equipped.bladeName
                  : telemetry.blade}
              </span>
              <span className="text-slate-600">·</span>
              <span className="text-sky-300 truncate">
                {telemetry.autoEquip && telemetry.equipped?.gunName
                  ? telemetry.equipped.gunName
                  : telemetry.gun}
              </span>
              {telemetry.autoEquip && telemetry.equipped?.shieldName && (
                <>
                  <span className="text-slate-600">·</span>
                  <span className="text-slate-400 truncate">{telemetry.equipped.shieldName}</span>
                </>
              )}
            </div>

            <span className="inline-flex items-center gap-0.5 font-mono-num text-[9px] text-slate-400 shrink-0">
              {telemetry.stateMode !== 'Normal' && (
                <span className="text-rose-300 font-bold mr-1">
                  {telemetry.stateMode === 'Unbound' ? 'UNBND' : 'ENRGD'}
                </span>
              )}
              <span>Override</span>
              {gearOverrideOpen ? (
                <ChevronUp className="w-3 h-3" />
              ) : (
                <ChevronDown className="w-3 h-3" />
              )}
            </span>
          </button>

          {resistedGearElements.length > 0 && (
            <div className="px-3 py-1 bg-amber-500/[0.16] border-t border-amber-400/35 flex items-center justify-between gap-2 font-mono-num text-[10px]">
              <span className="inline-flex items-center gap-1.5 text-amber-200 font-bold truncate">
                <AlertTriangle className="w-3 h-3 text-amber-400 shrink-0" />
                <span>
                  {resistedGearElements
                    .map((r) => `${r.element.toUpperCase()} RESISTED`)
                    .join(' · ')}
                </span>
              </span>
              <span className="text-[9px] text-amber-300/95 truncate shrink-0">
                {resistedGearElements[0].slots.join('+')} vs{' '}
                {resistedGearElements[0].resistedBy.slice(0, 2).join(', ')}
              </span>
            </div>
          )}

          {gearOverrideOpen && (
            <div className="px-3 py-2 bg-white/[0.03] border-t border-white/[0.06] flex flex-wrap items-center gap-1.5">
              <button
                onClick={() => updateConfig({ autoEquip: !telemetry.autoEquip })}
                className={`px-1.5 py-0.5 rounded font-mono-num text-[9px] font-bold cursor-pointer ${
                  telemetry.autoEquip
                    ? 'bg-emerald-500/20 text-emerald-300'
                    : 'bg-white/[0.08] text-slate-300 hover:text-white'
                }`}
              >
                {telemetry.autoEquip ? 'AUTO ON' : 'SYNC AUTO'}
              </button>

              <select
                value={telemetry.blade}
                onChange={(e) =>
                  updateConfig({
                    blade: e.target.value as Exclude<BladeWeapon, 'All'>,
                    autoEquip: false,
                  })
                }
                className="bg-black/60 border border-white/12 rounded px-1.5 py-0.5 text-[11px] text-amber-200 focus:border-amber-400 focus:outline-none cursor-pointer"
              >
                {BLADE_OPTIONS.map((b) => (
                  <option key={b} value={b} className="bg-[#0B0F15] text-white">
                    {b}
                  </option>
                ))}
              </select>

              <select
                value={telemetry.gun}
                onChange={(e) =>
                  updateConfig({
                    gun: e.target.value as Exclude<GunWeapon, 'All'>,
                    autoEquip: false,
                  })
                }
                className="bg-black/60 border border-white/12 rounded px-1.5 py-0.5 text-[11px] text-sky-200 focus:border-sky-400 focus:outline-none cursor-pointer"
              >
                {GUN_OPTIONS.map((g) => (
                  <option key={g} value={g} className="bg-[#0B0F15] text-white">
                    {g}
                  </option>
                ))}
              </select>

              <div className="ml-auto flex items-center rounded bg-black/50 p-0.5">
                {STATE_OPTIONS.map((st) => {
                  const active = telemetry.stateMode === st;
                  return (
                    <button
                      key={st}
                      onClick={() => updateConfig({ stateMode: st })}
                      className={`px-1.5 py-0.5 rounded text-[9px] font-mono-num font-bold transition-colors cursor-pointer ${
                        active ? 'bg-[#E63946] text-white' : 'text-slate-400 hover:text-slate-200'
                      }`}
                    >
                      {st === 'Normal' ? 'NORM' : st === 'Unbound' ? 'UNBND' : 'ENRGD'}
                    </button>
                  );
                })}
              </div>
            </div>
          )}
        </div>

        {/* 3. De-Boxed Frameless Scrollable Briefing */}
        <div className="flex-1 overflow-y-auto overlay-scroll px-3 py-2.5 space-y-3">
          {/* Frameless DPS Meter */}
          {telemetry.showDps && (
            <div className="pb-2.5 border-b border-white/10">
              <DpsMeterSection
                combat={telemetry.combat}
                compact={false}
                dpsOnly={telemetry.dpsOnly}
                clickThrough={telemetry.clickThrough}
                ghostText={isGhostText}
                onReset={resetDpsParse}
                onToggleObserver={(next) => updateConfig({ dpsEnabled: next })}
                onToggleDpsOnly={() =>
                  updateConfig({ compact: true, dpsOnly: true, showDps: true })
                }
              />
            </div>
          )}

          {/* Clean Frameless Mission Header + Cut-In */}
          <div className="flex items-center justify-between gap-2.5">
            <div className="min-w-0 flex-1">
              <div className="flex items-center gap-1.5 flex-wrap font-mono-num text-[10px]">
                <span className="font-bold text-sky-300">
                  {rankLabel} {activeMission.category}
                </span>
                {activeMission.isSurvival && (
                  <>
                    <span className="text-slate-600">·</span>
                    <span className="font-bold text-amber-300">
                      {activeSurvivalPhase > 0
                        ? `PHASE ${activeSurvivalPhase}/${survivalTotal}`
                        : `${survivalTotal}P SURVIVAL`}
                    </span>
                  </>
                )}
                {inField && (
                  <>
                    <span className="text-slate-600">·</span>
                    <span className="font-bold text-emerald-300">IN FIELD</span>
                  </>
                )}
              </div>
              <h1 className="font-display font-bold text-[18px] leading-tight text-[#F4F6F9] mt-0.5 truncate">
                {missionTitle}
              </h1>
              <p className="text-[11px] text-slate-400 truncate">{activeMission.field}</p>
            </div>

            {flagship && (
              <OverlayFlagshipStrip
                aragami={flagship}
                extraCount={Math.max(0, targets.length - 1)}
              />
            )}
          </div>

          {targets.length === 0 ? (
            <div className="py-4 text-center text-xs text-slate-400">
              Training / cutscene mission — no Aragami combat dossier linked.
            </div>
          ) : (
            <>
              {/* Borderless Loadout Summary (Crimson Left Accent Rail) */}
              <div className="pl-2.5 border-l-2 border-[#E63946]/85 space-y-1.5">
                {/* WEAK TO */}
                <div className="flex items-center gap-2 flex-wrap">
                  <span className="font-mono-num text-[9px] font-bold text-emerald-400 w-12 shrink-0">
                    WEAK
                  </span>
                  {loadout.bestElements.length > 0 ? (
                    loadout.bestElements.slice(0, 3).map((rec) => (
                      <span
                        key={rec.element}
                        className={`inline-flex items-center gap-1 px-1.5 py-0.2 rounded text-[11px] font-semibold ${ELEMENT_META[rec.element].bgWeak} ${ELEMENT_META[rec.element].textWeak}`}
                      >
                        <ElementIcon element={rec.element} className="w-3 h-3" />
                        <span>{rec.element}</span>
                        <span className="font-mono-num text-[10px] opacity-85">
                          {rec.weakCount}/{targets.length}
                          {rec.resistCount > 0 ? ` (-${rec.resistCount})` : ''}
                        </span>
                      </span>
                    ))
                  ) : (
                    <span className="text-[11px] text-slate-400">Non-Elemental</span>
                  )}
                </div>

                {/* DEFEND */}
                <div className="flex items-center gap-2 flex-wrap">
                  <span className="font-mono-num text-[9px] font-bold text-rose-300/90 w-12 shrink-0 inline-flex items-center gap-0.5">
                    <Shield className="w-2.5 h-2.5" />
                    DEF
                  </span>
                  {loadout.incomingThreats.length > 0 ? (
                    loadout.incomingThreats.map((inc) => (
                      <ElementBadge key={inc.element} element={inc.element} variant="attack" compact />
                    ))
                  ) : (
                    <span className="text-[11px] text-slate-400">Physical only</span>
                  )}
                </div>

                {/* DAMAGE */}
                <div className="flex items-center gap-2 flex-wrap">
                  <span className="font-mono-num text-[9px] font-bold text-slate-400 w-12 shrink-0">
                    DMG
                  </span>
                  {loadout.physicalCounts.map((pt) => (
                    <PhysicalBadge key={pt.type} type={pt.type} compact />
                  ))}
                </div>

                {/* TAILORED BLOOD ART */}
                {bladeArt && (
                  <div className="pt-1 flex items-start gap-2">
                    <Sparkles className="w-3.5 h-3.5 text-[#F2B705] shrink-0 mt-0.5" />
                    <div className="min-w-0">
                      <div className="text-[11px] font-semibold text-[#FDE68A] leading-snug">
                        {bladeArt.art.name}
                        <span className="font-mono-num text-[9px] text-amber-300/80 ml-1.5">
                          · {bladeArt.roleTag}
                        </span>
                      </div>
                      <p className="text-[10px] text-slate-400 leading-tight mt-0.5">
                        {bladeArt.reason}
                      </p>
                    </div>
                  </div>
                )}
              </div>

              {/* Clean Frameless WHERE TO HIT List */}
              <div className="pt-2 border-t border-white/10 space-y-2">
                <div className="flex items-center justify-between gap-2">
                  <span className="font-display font-bold text-[11px] tracking-[0.14em] uppercase text-[#F2B705] truncate">
                    WHERE TO HIT · {telemetry.blade.toUpperCase()} + {telemetry.gun.toUpperCase()}
                  </span>
                  {(hiddenSmallCount > 0 || telemetry.showSmallEnemies) && (
                    <button
                      onClick={() =>
                        updateConfig({ showSmallEnemies: !telemetry.showSmallEnemies })
                      }
                      title="Show or hide Small Aragami mobs"
                      className={`px-1.5 py-0.5 rounded font-mono-num text-[9px] font-bold shrink-0 cursor-pointer transition-colors ${
                        telemetry.showSmallEnemies
                          ? 'bg-sky-500/22 text-sky-200'
                          : 'bg-white/[0.07] hover:bg-white/[0.14] text-slate-300 hover:text-white'
                      }`}
                    >
                      {telemetry.showSmallEnemies ? 'All ON' : `+${hiddenSmallCount} Small`}
                    </button>
                  )}
                </div>

                {allDefeatedInField ? (
                  <div className="py-2 text-center font-mono-num text-xs font-bold text-emerald-300">
                    ALL TARGETS DEFEATED · {defeatedCount} DOWN
                  </div>
                ) : (
                  <div className="space-y-2">
                    {visibleCards.map((entry) => (
                      <TargetHitzoneRow
                        key={entry.key}
                        entry={entry}
                        blade={telemetry.blade}
                        gun={telemetry.gun}
                        fallbackState={telemetry.stateMode}
                        compact={false}
                      />
                    ))}
                  </div>
                )}
              </div>
            </>
          )}
        </div>

        {/* 4. Whisper-Quiet 1-Line Footer */}
        <div className="px-3 py-1.5 border-t border-white/10 flex items-center justify-between gap-2 text-[9px] font-mono-num text-slate-500">
          <div className="flex items-center gap-1.5 truncate">
            <GripHorizontal className="w-3 h-3 text-slate-600 shrink-0" />
            <span className="truncate">{telemetry.statusText}</span>
          </div>
          <span className="shrink-0">F8 Mini · F9 Lock · F10 Hide</span>
        </div>
      </div>
    </div>
  );
};
