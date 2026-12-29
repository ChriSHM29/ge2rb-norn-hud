import adviceRaw from '../data/bloodArtAdvice.json';
import { Aragami, BloodArt, ElementType, Mission, PhysicalType, Stage, StageSalvageTier } from '../types';

export interface LoadoutAdvice {
  bestElements: { element: ElementType; weakCount: number; resistCount: number; score: number }[];
  incomingThreats: { element: ElementType; count: number }[];
  physicalCounts: { type: PhysicalType; count: number }[];
  totalTargets: number;
}

export interface BloodArtRecommendation {
  art: BloodArt;
  physicalType: PhysicalType;
  roleTag: string;
  reason: string;
  score: number;
}

const COMBAT_ELEMENTS: ElementType[] = ['Blaze', 'Freeze', 'Spark', 'Divine'];
const PHYS_TYPES: PhysicalType[] = ['Sunder', 'Crush', 'Pierce'];

// Its parts break about 100 times easier than those of others its size
const FRAGILE = ['golden-gboro-gboro'];
const SIZE_PRIORITY: Record<Aragami['size'], number> = {
  Large: 4,
  'God Arc Soldier': 3,
  Medium: 2,
  Small: 1,
};

/**
 * Picks the main showcase Aragami for a mission's right-side ENEMY cut-in banner.
 * Prioritizes Large/Boss/Deusphage/Psion targets over small mobs.
 */
export function getFlagshipTarget(
  mission: Mission,
  aragamiById: Record<string, Aragami>
): Aragami | null {
  const targets = mission.targetIds.map((id) => aragamiById[id]).filter(Boolean);
  if (!targets.length) return null;

  return [...targets].sort((a, b) => {
    const sizeDiff = (SIZE_PRIORITY[b.size] || 0) - (SIZE_PRIORITY[a.size] || 0);
    if (sizeDiff !== 0) return sizeDiff;
    const fragileDiff = Number(FRAGILE.includes(a.id)) - Number(FRAGILE.includes(b.id));
    if (fragileDiff !== 0) return fragileDiff;
    const aBoss = a.tags.includes('Deusphage') || a.tags.includes('Psion') ? 1 : 0;
    const bBoss = b.tags.includes('Deusphage') || b.tags.includes('Psion') ? 1 : 0;
    if (bBoss !== aBoss) return bBoss - aBoss;
    return (b.minRank || 0) - (a.minRank || 0);
  })[0];
}

export function computeMissionLoadout(mission: Mission, aragamiById: Record<string, Aragami>): LoadoutAdvice {
  const targets = mission.targetIds.map((id) => aragamiById[id]).filter(Boolean);
  const bestElements = COMBAT_ELEMENTS.map((el) => {
    const weakCount = targets.filter((a) => a.weaknesses.includes(el)).length;
    const resistCount = targets.filter((a) => a.resistances.includes(el)).length;
    return {
      element: el,
      weakCount,
      resistCount,
      score: weakCount * 2 - resistCount * 2,
    };
  })
    .filter((x) => x.weakCount > 0)
    .sort((a, b) => b.score - a.score || b.weakCount - a.weakCount);

  const incomingThreats = COMBAT_ELEMENTS.map((el) => ({
    element: el,
    count: targets.filter((a) => a.attackElements.includes(el)).length,
  }))
    .filter((x) => x.count > 0)
    .sort((a, b) => b.count - a.count);

  // On a tie, the types the main target is weak to go first
  const mainTypes = getFlagshipTarget(mission, aragamiById)?.physicalWeaknesses ?? [];
  const mainOrder = (t: PhysicalType) => (mainTypes.includes(t) ? mainTypes.indexOf(t) : 9);
  const physicalCounts = PHYS_TYPES.map((pt) => ({
    type: pt,
    count: targets.filter((a) => a.physicalWeaknesses.includes(pt)).length,
  }))
    .filter((x) => x.count > 0)
    .sort((a, b) => b.count - a.count || mainOrder(a.type) - mainOrder(b.type));

  return {
    bestElements,
    incomingThreats,
    physicalCounts,
    totalTargets: targets.length,
  };
}

interface BloodArtRule {
  art: string;
  until?: string;
  role: string;
  why: string;
  when: {
    survival?: boolean;
    crowd?: boolean;
    flying?: boolean;
    tall?: boolean;
    large?: boolean;
    low?: boolean;
    resisted?: boolean;
    type?: string;
    minHit?: number;
    maxHit?: number;
  };
}

// Shared with the overlay (overlay/tactical_advisor.py reads the same file the same way)
const BLOOD_ART_ADVICE = adviceRaw as { flying: string[]; tall: string[]; blades: Record<string, BloodArtRule[]> };

/**
 * Blood Art for the main target of a mission: the first rule of bloodArtAdvice.json that fits the blade.
 */
function pickBloodArt(
  mission: Mission,
  blade: Exclude<BladeWeapon, 'All'>,
  aragamiById: Record<string, Aragami>,
  baById: Map<string, BloodArt>
): BloodArtRecommendation | null {
  const main = getFlagshipTarget(mission, aragamiById);
  if (!main) return null;
  const targetCount = mission.targetIds.filter((id) => aragamiById[id]).length;
  const top = getWeaponHitGuideForAragami(main, blade, 'All').bladeHits[0];
  const pct = top?.dmgPct ?? null;
  const big = main.size === 'Large' || main.size === 'God Arc Soldier';
  const flying = BLOOD_ART_ADVICE.flying.includes(main.id);
  const facts: Record<string, boolean | string | undefined> = {
    survival: mission.isSurvival,
    crowd: targetCount >= 3 && !big,
    flying,
    tall: flying || BLOOD_ART_ADVICE.tall.includes(main.id),
    large: big,
    low: pct !== null && pct >= 50 && /\b(legs?|feet|claws?)\b/i.test(top.part),
    resisted: false, // the page does not know the equipped element
    type: top?.type,
  };
  const rule = BLOOD_ART_ADVICE.blades[blade].find(
    (r) =>
      baById.has(r.art) &&
      Object.entries(r.when).every(([key, want]) => {
        if (key === 'minHit') return pct !== null && pct >= (want as number);
        if (key === 'maxHit') return pct !== null && pct <= (want as number);
        return facts[key] === want;
      })
  );
  if (!rule) return null;

  const art = baById.get(rule.art)!;
  const first = art.ranks[0]?.rank ?? 'I';
  const until = rule.until ? baById.get(rule.until) : undefined;
  const unlock = first === 'I' ? '' : ` Starts at rank ${first}${until ? `. Until then: ${until.name}` : ''}.`;
  return {
    art,
    physicalType: top?.type ?? BLADE_WEAPON_MAP[blade].types[0],
    roleTag: rule.role,
    reason: rule.why.replace('{target}', main.name).replace('{part}', top?.part ?? 'its weak point') + unlock,
    score: pct ?? (top ? 1 : 0), // not measured: blades it is weak to go before the rest
  };
}

/**
 * Blood Arts for the three blades that do the most damage to the mission's main target.
 */
export function recommendBloodArtsForMission(
  mission: Mission,
  aragamiById: Record<string, Aragami>,
  bloodArts: BloodArt[]
): BloodArtRecommendation[] {
  const baById = new Map(bloodArts.map((b) => [b.id, b]));
  return (Object.keys(BLADE_WEAPON_MAP) as Exclude<BladeWeapon, 'All'>[])
    .map((blade) => pickBloodArt(mission, blade, aragamiById, baById))
    .filter((r): r is BloodArtRecommendation => r !== null)
    .sort((a, b) => b.score - a.score)
    .slice(0, 3);
}

export interface BestFarmPick {
  tierLabel: string;
  rankRange: string;
  mission: Mission;
  isSolo: boolean;
  isCleanBoss: boolean;
  otherTargetsCount: number;
  fastTag: string;
}

const COMPACT_STAGE_IDS = new Set([
  'aegis',
  'city-of-mercy',
  'forgotten-carrier',
  'abandoned-city',
  'god-arc-soldier-warehouse',
]);

/**
 * Deterministically ranks the fastest repeat-farm mission for an Aragami in each
 * GE2RB progression bracket (Low R1–6, Mid R7–10, Rage Burst R11–15).
 * Prioritizes 1v1 solo / single-boss hunts, non-Survival, Standard/Free repeatable missions.
 */
export function computeBestFarmMissions(
  aragamiId: string,
  missions: Mission[],
  aragamiById: Record<string, Aragami>
): BestFarmPick[] {
  const matching = missions.filter((m) => m.targetIds.includes(aragamiId));
  if (!matching.length) return [];

  const tiers = [
    { tierLabel: 'Low Rank', rankRange: 'R01–R06', min: 1, max: 6 },
    { tierLabel: 'High Rank', rankRange: 'R07–R10', min: 7, max: 10 },
    { tierLabel: 'Rage Burst', rankRange: 'R11–R15', min: 11, max: 15 },
  ];

  const results: BestFarmPick[] = [];

  for (const tier of tiers) {
    const candidates = matching.filter((m) => {
      const r = m.rank ?? 1;
      return r >= tier.min && r <= tier.max;
    });
    if (!candidates.length) continue;

    let best: Mission | null = null;
    let bestScore = -9999;
    let bestMeta = { isSolo: false, isCleanBoss: false, otherTargetsCount: 0, fastTag: '' };

    for (const m of candidates) {
      let score = 0;
      const otherIds = m.targetIds.filter((id) => id !== aragamiId);
      const otherBig = otherIds.filter((id) => {
        const sz = aragamiById[id]?.size;
        return sz === 'Large' || sz === 'Medium' || sz === 'God Arc Soldier';
      });

      const isSolo = otherIds.length === 0;
      const isCleanBoss = otherBig.length === 0;

      if (!m.isSurvival) score += 55;
      else score -= m.phases.length * 12;

      if (m.category === 'Standard') score += 32;
      else if (m.category === 'Hard') score += 24;
      else if (m.category === 'Extra Story') score += 16;
      else if (m.category === 'DLC') score += 14;
      else score -= 22; // Special Duties / random urgent spawns

      if (isSolo) score += 45;
      else if (isCleanBoss) score += 26 - otherIds.length * 3;
      else score -= otherBig.length * 18 + otherIds.length * 2;

      if (m.fieldId && COMPACT_STAGE_IDS.has(m.fieldId)) score += 7;

      // Slight preference for lower rank inside bracket for faster kill speed
      score -= ((m.rank ?? tier.min) - tier.min) * 0.5;

      if (score > bestScore) {
        bestScore = score;
        best = m;
        const fastTag = isSolo
          ? '1v1 SOLO'
          : isCleanBoss
          ? 'ONLY BOSS (+MOBS)'
          : m.isSurvival
          ? `${m.phases.length}P SURVIVAL`
          : `${m.targetIds.length} TARGETS`;
        bestMeta = {
          isSolo,
          isCleanBoss,
          otherTargetsCount: otherIds.length,
          fastTag,
        };
      }
    }

    if (best) {
      results.push({
        tierLabel: tier.tierLabel,
        rankRange: tier.rankRange,
        mission: best,
        ...bestMeta,
      });
    }
  }

  return results;
}

const SALVAGE_STAGE_SPEED_ORDER: Record<string, number> = {
  'city-of-mercy': 1,
  'forgotten-carrier': 2,
  'abandoned-city': 3,
  'wailing-plains': 4,
  'sunken-grid': 5,
  'tranquil-temple': 6,
  'infernal-subway': 7,
  'valley-of-the-blue-ice': 8,
  'scarred-walls': 9,
};

export function getFastestSalvageStageId(stageIds: string[]): string | null {
  if (!stageIds.length) return null;
  return [...stageIds].sort(
    (a, b) => (SALVAGE_STAGE_SPEED_ORDER[a] ?? 50) - (SALVAGE_STAGE_SPEED_ORDER[b] ?? 50)
  )[0];
}

export interface TopHitSpot {
  part: string;
  mode: 'Blade' | 'Gun';
  type: PhysicalType;
  dmgPct: number | null;
  multLabel: string;
}

export function formatHitzoneMultiplier(dmgPct: number): string {
  return `x${(dmgPct / 50).toFixed(1)}`;
}

export function getHitzoneCellStyle(dmgPct: number | null): {
  cellClass: string;
  tierLabel: string;
} {
  if (dmgPct === null || Number.isNaN(dmgPct)) {
    return { cellClass: 'bg-slate-900/50 text-slate-600 border-slate-800/60', tierLabel: 'N/A' };
  }
  if (dmgPct >= 70) {
    return {
      cellClass: 'bg-[#E63946]/30 text-[#FFE58F] border-[#F2B705]/65 font-bold shadow-[inset_0_0_10px_rgba(242,183,5,0.18)]',
      tierLabel: 'CRIT WEAKPOINT',
    };
  }
  if (dmgPct >= 50) {
    return {
      cellClass: 'bg-emerald-500/20 text-emerald-200 border-emerald-500/45 font-semibold',
      tierLabel: 'EFFECTIVE',
    };
  }
  if (dmgPct >= 30) {
    return {
      cellClass: 'bg-amber-500/12 text-amber-200/85 border-amber-500/25',
      tierLabel: 'MODERATE',
    };
  }
  return {
    cellClass: 'bg-[#0B1018] text-slate-500 border-slate-800/70',
    tierLabel: 'RESISTED / HARD',
  };
}

/**
 * Extracts the top 3 highest-damage physical hit spots (part + Blade/Gun + Slash/Crush/Pierce)
 * from an Aragami's Normal hitzone table, falling back cleanly to verified qualitative weakpoints.
 */
export function getTopHitSpotsForAragami(aragami: Aragami): TopHitSpot[] {
  const normalState = aragami.hitzoneStates?.[0];
  if (normalState && normalState.parts.length > 0) {
    const candidates: TopHitSpot[] = [];
    for (const p of normalState.parts) {
      const cleanPart = p.part.replace(/\s*\(Unbound\)/i, '').trim();
      const entries: { mode: 'Blade' | 'Gun'; type: PhysicalType; val: number | null }[] = [
        { mode: 'Blade', type: 'Sunder', val: p.bladeSunder },
        { mode: 'Blade', type: 'Crush', val: p.bladeCrush },
        { mode: 'Blade', type: 'Pierce', val: p.bladePierce },
        { mode: 'Gun', type: 'Crush', val: p.gunCrush },
        { mode: 'Gun', type: 'Pierce', val: p.gunPierce },
      ];
      // Pick the single strongest damage type on this body part
      entries.sort((a, b) => (b.val ?? -1) - (a.val ?? -1));
      const best = entries[0];
      if (best && best.val !== null && best.val >= 45) {
        candidates.push({
          part: cleanPart,
          mode: best.mode,
          type: best.type,
          dmgPct: best.val,
          multLabel: formatHitzoneMultiplier(best.val),
        });
      }
    }
    candidates.sort((a, b) => (b.dmgPct ?? 0) - (a.dmgPct ?? 0));
    const unique: TopHitSpot[] = [];
    const seenParts = new Set<string>();
    for (const c of candidates) {
      if (seenParts.has(c.part.toLowerCase())) continue;
      seenParts.add(c.part.toLowerCase());
      unique.push(c);
      if (unique.length === 3) break;
    }
    if (unique.length > 0) return unique;
  }

  // Fallback: verified qualitative weakpoints (no fake numbers!)
  return aragami.weakpoints.slice(0, 3).map((wp) => ({
    part: wp.part,
    mode: 'Blade',
    type: wp.types[0] || 'Sunder',
    dmgPct: null,
    multLabel: 'Weak',
  }));
}

export type BladeWeapon =
  | 'All'
  | 'Short Blade'
  | 'Long Blade'
  | 'Buster Blade'
  | 'Boost Hammer'
  | 'Charge Spear'
  | 'Variant Scythe';

export type GunWeapon = 'All' | 'Sniper' | 'Assault' | 'Blast' | 'Shotgun';

export const BLADE_WEAPON_MAP: Record<Exclude<BladeWeapon, 'All'>, { types: PhysicalType[]; label: string }> = {
  'Short Blade': { types: ['Sunder', 'Pierce'], label: 'Slash / Pierce' },
  'Long Blade': { types: ['Sunder'], label: 'Slash' },
  'Buster Blade': { types: ['Crush', 'Sunder'], label: 'Crush / Slash' },
  'Boost Hammer': { types: ['Crush'], label: 'Crush' },
  'Charge Spear': { types: ['Pierce'], label: 'Pierce' },
  'Variant Scythe': { types: ['Sunder'], label: 'Slash' },
};

export const GUN_WEAPON_MAP: Record<Exclude<GunWeapon, 'All'>, { types: PhysicalType[]; label: string }> = {
  Sniper: { types: ['Pierce'], label: 'Gun Pierce' },
  Assault: { types: ['Pierce'], label: 'Gun Pierce' },
  Blast: { types: ['Crush'], label: 'Gun Crush' },
  Shotgun: { types: ['Crush', 'Pierce'], label: 'Gun Crush / Pierce' },
};

export type HitzoneStateMode = 'Normal' | 'Unbound' | 'Enraged' | 'Unbound-Enraged';

export interface WeaponHitGuide {
  bladeHits: TopHitSpot[];
  bladeAvoid: { part: string; dmgPct: number }[];
  gunHits: TopHitSpot[];
  stateUsed: string;
  note?: string;
}

/**
 * Picks the best matching Blood Art specifically for the player's equipped Blade weapon class.
 */
export function recommendBloodArtForBlade(
  mission: Mission,
  blade: BladeWeapon,
  aragamiById: Record<string, Aragami>,
  bloodArts: BloodArt[]
): BloodArtRecommendation | null {
  const targets = mission.targetIds.map((id) => aragamiById[id]).filter(Boolean);
  if (!targets.length || !bloodArts.length) return null;

  if (blade === 'All') {
    return recommendBloodArtsForMission(mission, aragamiById, bloodArts)[0] || null;
  }

  return pickBloodArt(mission, blade, aragamiById, new Map(bloodArts.map((b) => [b.id, b])));
}

/**
 * Computes exact per-part "WHERE TO HIT" and "AVOID" spots tailored to the player's
 * equipped Blade, Gun, and active Aragami combat state (Normal / Unbound / Enraged).
 */
export function getWeaponHitGuideForAragami(
  aragami: Aragami,
  blade: BladeWeapon,
  gun: GunWeapon,
  stateMode: HitzoneStateMode = 'Normal'
): WeaponHitGuide {
  if (blade === 'All' && gun === 'All') {
    return {
      bladeHits: getTopHitSpotsForAragami(aragami),
      bladeAvoid: [],
      gunHits: [],
      stateUsed: aragami.hitzoneStates?.[0]?.state || 'Normal',
    };
  }

  const bladeTypes: PhysicalType[] =
    blade === 'All' ? ['Sunder', 'Crush', 'Pierce'] : BLADE_WEAPON_MAP[blade].types;
  const gunTypes: PhysicalType[] =
    gun === 'All' ? ['Crush', 'Pierce'] : GUN_WEAPON_MAP[gun].types;

  const states = aragami.hitzoneStates || [];
  let chosenState = states[0];
  if (states.length > 1 && stateMode !== 'Normal') {
    const findState = (pred: (low: string) => boolean) =>
      states.find((s) => pred(s.state.toLowerCase()));

    if (stateMode === 'Unbound-Enraged') {
      chosenState =
        findState((l) => l.includes('unb') && l.includes('enr')) ||
        findState((l) => l.includes('enr')) ||
        findState((l) => l.includes('unb')) ||
        states[0];
    } else if (stateMode === 'Enraged') {
      chosenState =
        findState((l) => l.includes('enr') && !l.includes('unb')) ||
        findState((l) => l.includes('enr')) ||
        states[0];
    } else if (stateMode === 'Unbound') {
      chosenState =
        findState((l) => l.includes('unb') && !l.includes('enr')) ||
        findState((l) => l.includes('unb')) ||
        states[0];
    }
  }

  if (chosenState && chosenState.parts.length > 0) {
    const bladeRows: TopHitSpot[] = [];
    const gunRows: TopHitSpot[] = [];

    for (const p of chosenState.parts) {
      const cleanPart = p.part.replace(/\s*\(Unbound\)/i, '').trim();

      // Best Blade score for equipped weapon's physical types
      const bladeValue = { Sunder: p.bladeSunder, Crush: p.bladeCrush, Pierce: p.bladePierce };
      const bChoices = bladeTypes.map((type) => ({ type, val: bladeValue[type] }));
      bChoices.sort((a, b) => (b.val ?? -1) - (a.val ?? -1));
      if (bChoices[0] && bChoices[0].val !== null) {
        bladeRows.push({
          part: cleanPart,
          mode: 'Blade',
          type: bChoices[0].type,
          dmgPct: bChoices[0].val,
          multLabel: formatHitzoneMultiplier(bChoices[0].val),
        });
      }

      // Best Gun score for equipped gun's physical types
      if (gun !== 'All') {
        const gChoices: { type: PhysicalType; val: number | null }[] = [];
        if (gunTypes.includes('Crush')) gChoices.push({ type: 'Crush', val: p.gunCrush });
        if (gunTypes.includes('Pierce')) gChoices.push({ type: 'Pierce', val: p.gunPierce });
        gChoices.sort((a, b) => (b.val ?? -1) - (a.val ?? -1));
        if (gChoices[0] && gChoices[0].val !== null) {
          gunRows.push({
            part: cleanPart,
            mode: 'Gun',
            type: gChoices[0].type,
            dmgPct: gChoices[0].val,
            multLabel: formatHitzoneMultiplier(gChoices[0].val),
          });
        }
      }
    }

    bladeRows.sort((a, b) => (b.dmgPct ?? 0) - (a.dmgPct ?? 0));
    gunRows.sort((a, b) => (b.dmgPct ?? 0) - (a.dmgPct ?? 0));

    const bladeHits = bladeRows.filter((r) => (r.dmgPct ?? 0) >= 45).slice(0, 3);
    const bladeAvoid = [...bladeRows]
      .reverse()
      .filter((r) => r.dmgPct !== null && r.dmgPct <= 20)
      .slice(0, 2)
      .map((r) => ({ part: r.part, dmgPct: r.dmgPct as number }));
    const goodGun = gunRows.filter((r) => (r.dmgPct ?? 0) >= 45).slice(0, 2);
    let gunHits = goodGun.length ? goodGun : gunRows.slice(0, 1);
    // Every gun can fire both damage types: when the other one does clearly more, it takes the second place
    if (gunHits.length && gunTypes.length === 1) {
      const type: PhysicalType = gunTypes[0] === 'Crush' ? 'Pierce' : 'Crush';
      const other = chosenState.parts
        .map((p) => ({ part: p.part.replace(/\s*\(Unbound\)/i, '').trim(), val: type === 'Crush' ? p.gunCrush : p.gunPierce }))
        .sort((a, b) => (b.val ?? -1) - (a.val ?? -1))[0];
      if (other && other.val !== null && other.val >= (gunHits[0].dmgPct ?? 0) + 15) {
        gunHits = [
          gunHits[0],
          { part: other.part, mode: 'Gun', type, dmgPct: other.val, multLabel: formatHitzoneMultiplier(other.val) },
        ];
      }
    }

    return {
      bladeHits: bladeHits.length ? bladeHits : bladeRows.slice(0, 2),
      bladeAvoid,
      gunHits: gun !== 'All' ? gunHits : [],
      stateUsed: chosenState.state,
    };
  }

  // Not measured: only parts known to be weak to what the equipped weapon does
  const matched = aragami.weakpoints
    .filter((wp) => wp.types.some((t) => bladeTypes.includes(t)))
    .slice(0, 3)
    .map((wp) => ({
      part: wp.part,
      mode: 'Blade' as const,
      type: bladeTypes.find((t) => wp.types.includes(t))!,
      dmgPct: null,
      multLabel: 'Weak',
    }));

  const typeName = (t: PhysicalType) => (t === 'Sunder' ? 'Slash' : t);
  const other = aragami.weakpoints.find((wp) => wp.types.length > 0);
  return {
    bladeHits: matched,
    bladeAvoid: [],
    gunHits: [],
    stateUsed: 'Not measured',
    note: matched.length
      ? undefined
      : other
      ? `${other.part} is weak to ${other.types.map(typeName).join(' and ')}; no data for your blade`
      : 'No damage data yet',
  };
}

export function getSalvageTierForRank(stage: Stage | undefined, rank: number | null): StageSalvageTier | null {
  if (!stage || !stage.salvageTiers.length) return null;
  if (!rank) return stage.salvageTiers[0];
  const exact = stage.salvageTiers.find((t) => rank >= t.minRank && rank <= t.maxRank);
  if (exact) return exact;
  if (rank > stage.salvageTiers[stage.salvageTiers.length - 1].maxRank) {
    return stage.salvageTiers[stage.salvageTiers.length - 1];
  }
  return stage.salvageTiers[0];
}

export const CATEGORY_STYLE: Record<string, string> = {
  Standard: 'bg-sky-500/15 text-sky-300 border-sky-500/40',
  Hard: 'bg-rose-500/15 text-rose-300 border-rose-500/45',
  'Extra Story': 'bg-amber-500/15 text-amber-300 border-amber-500/45',
  'Special Duties': 'bg-purple-500/15 text-purple-300 border-purple-500/45',
  DLC: 'bg-emerald-500/15 text-emerald-300 border-emerald-500/45',
  'Special Duties (DLC)': 'bg-fuchsia-500/15 text-fuchsia-300 border-fuchsia-500/45',
};

export const MATERIAL_CAT_STYLE: Record<string, string> = {
  'Metal & Ore': 'bg-slate-500/20 text-slate-200 border-slate-400/40',
  'Mineral & Crystal': 'bg-cyan-500/18 text-cyan-200 border-cyan-400/45',
  'Fiber & Cloth': 'bg-amber-500/16 text-amber-200 border-amber-400/40',
  'Organic & Medical': 'bg-emerald-500/16 text-emerald-200 border-emerald-400/40',
  'Relic & Salvage': 'bg-orange-500/16 text-orange-200 border-orange-400/40',
  'Rare & High-Tier': 'bg-purple-500/20 text-purple-200 border-purple-400/50',
  'Small Aragami Material': 'bg-teal-500/15 text-teal-200 border-teal-400/40',
  'Medium Aragami Material': 'bg-indigo-500/18 text-indigo-200 border-indigo-400/45',
  'Large Aragami Material': 'bg-rose-500/18 text-rose-200 border-rose-400/45',
};
