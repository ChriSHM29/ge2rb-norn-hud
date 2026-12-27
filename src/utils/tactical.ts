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
    const aBoss = a.tags.includes('Deusphage') || a.tags.includes('Psion') ? 1 : 0;
    const bBoss = b.tags.includes('Deusphage') || b.tags.includes('Psion') ? 1 : 0;
    if (bBoss !== aBoss) return bBoss - aBoss;
    const sizeDiff = (SIZE_PRIORITY[b.size] || 0) - (SIZE_PRIORITY[a.size] || 0);
    if (sizeDiff !== 0) return sizeDiff;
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

  const physicalCounts = PHYS_TYPES.map((pt) => ({
    type: pt,
    count: targets.filter((a) => a.physicalWeaknesses.includes(pt)).length,
  }))
    .filter((x) => x.count > 0)
    .sort((a, b) => b.count - a.count);

  return {
    bestElements,
    incomingThreats,
    physicalCounts,
    totalTargets: targets.length,
  };
}

interface BloodArtProfile {
  id: string;
  physicalType: PhysicalType;
  roleTag: string;
  traits: ('armor' | 'air' | 'agile' | 'horde' | 'sustain' | 'elemental' | 'giant' | 'weakpoint')[];
  reasonFn: (flagshipName: string, bestEl?: ElementType) => string;
}

const CURATED_BLOOD_ART_PROFILES: BloodArtProfile[] = [
  // CRUSH (Buster Blade & Boost Hammer)
  {
    id: 'buster-blade-cc-breaker',
    physicalType: 'Crush',
    roleTag: 'Armor Break',
    traits: ['armor', 'giant'],
    reasonFn: (name) => `Ignores heavy defense — melts ${name}'s armor and hard bond parts.`,
  },
  {
    id: 'boost-hammer-final-blow',
    physicalType: 'Crush',
    roleTag: 'Crush Burst',
    traits: ['armor', 'weakpoint', 'giant'],
    reasonFn: (name) => `High-multiplier Boost Impact shatters ${name}'s Crush weakpoints quickly.`,
  },
  {
    id: 'boost-hammer-tenderizer',
    physicalType: 'Crush',
    roleTag: 'Rapid Crush',
    traits: ['armor', 'agile', 'weakpoint'],
    reasonFn: (name) => `Accelerated Boost Rush punishes ${name}'s exposed head and bonds.`,
  },
  {
    id: 'buster-blade-rage-counter',
    physicalType: 'Crush',
    roleTag: 'Parry Counter',
    traits: ['agile'],
    reasonFn: (name) => `Turns ${name}'s aggressive rush charges into massive counter-crush openings.`,
  },
  {
    id: 'boost-hammer-angel-beat',
    physicalType: 'Crush',
    roleTag: 'Survival Sustain',
    traits: ['sustain', 'horde'],
    reasonFn: () => 'Restores HP & stamina on hit — keeps you going across multi-phase Survival waves.',
  },
  {
    id: 'buster-blade-crush-wave',
    physicalType: 'Crush',
    roleTag: 'AoE Shockwave',
    traits: ['horde', 'armor'],
    reasonFn: () => 'Oracle waves extend Crush range to control clustered Aragami safely.',
  },
  {
    id: 'boost-hammer-prominence',
    physicalType: 'Crush',
    roleTag: 'High-Reach Crush',
    traits: ['air', 'giant'],
    reasonFn: (name) => `Upward Boost Impact reaches ${name}'s elevated head and floating core.`,
  },
  {
    id: 'buster-blade-cc-the-end',
    physicalType: 'Crush',
    roleTag: 'Boss Finisher',
    traits: ['giant'],
    reasonFn: (name) => `Maximum Burst-3 Charge Crush deletes ${name} during staggered windows.`,
  },

  // PIERCE (Charge Spear & Short Blade)
  {
    id: 'charge-spear-crimson-glide',
    physicalType: 'Pierce',
    roleTag: 'Pierce Rush',
    traits: ['weakpoint', 'agile', 'giant'],
    reasonFn: (name) => `Multi-hit Charge Glide shreds ${name}'s Pierce-vulnerable weakpoints.`,
  },
  {
    id: 'charge-spear-pain-stinger',
    physicalType: 'Pierce',
    roleTag: 'Crit Pierce',
    traits: ['weakpoint', 'agile'],
    reasonFn: (name) => `Boosted critical thrust maximizes damage on ${name}'s exposed core/head.`,
  },
  {
    id: 'charge-spear-comet-strike',
    physicalType: 'Pierce',
    roleTag: 'Anti-Air Pierce',
    traits: ['air'],
    reasonFn: (name) => `Aerial Charge Glide intercepts ${name} midair and hits high floating weakpoints.`,
  },
  {
    id: 'short-blade-astral-dive',
    physicalType: 'Pierce',
    roleTag: 'Anti-Air Dive',
    traits: ['air', 'agile'],
    reasonFn: (name) => `Charged aerial dive locks onto ${name}'s high weakpoints with fast recovery.`,
  },
  {
    id: 'short-blade-killer-bee-stab',
    physicalType: 'Pierce',
    roleTag: 'Agile Thrust',
    traits: ['agile', 'weakpoint'],
    reasonFn: (name) => `Backstep-lunge precision thrust dodges ${name}'s counterattacks cleanly.`,
  },
  {
    id: 'short-blade-raider-stab',
    physicalType: 'Pierce',
    roleTag: 'HP Sustain',
    traits: ['sustain'],
    reasonFn: () => 'Heals HP on pierce lunges — reduces healing item drain in Survival missions.',
  },
  {
    id: 'short-blade-windcutter-barrage',
    physicalType: 'Sunder',
    roleTag: 'Wave Clear',
    traits: ['horde', 'elemental'],
    reasonFn: () => 'Rapid slicing Oracle waves sweep packs of small and medium Aragami.',
  },

  // SLASH / SUNDER (Long Blade & Variant Scythe)
  {
    id: 'variant-scythe-execution',
    physicalType: 'Sunder',
    roleTag: 'Slash Finisher',
    traits: ['weakpoint', 'giant'],
    reasonFn: (name) => `Huge Slash multiplier bursts down ${name} whenever a weakpoint opens.`,
  },
  {
    id: 'variant-scythe-will-o-wisp-cutter',
    physicalType: 'Sunder',
    roleTag: 'Elemental Amp',
    traits: ['elemental', 'weakpoint'],
    reasonFn: (name, el) =>
      el
        ? `Amplifies ${el} elemental damage — huge synergy against ${name}'s ${el} weakness.`
        : `Amplifies elemental weakness output across ${name}'s vulnerable parts.`,
  },
  {
    id: 'long-blade-arc-caliber',
    physicalType: 'Sunder',
    roleTag: 'Weakpoint Slash',
    traits: ['weakpoint', 'agile'],
    reasonFn: (name) => `Extra critical multiplier rewards targeting ${name}'s Slash weakpoints (tail/limbs).`,
  },
  {
    id: 'long-blade-aerial-caliber',
    physicalType: 'Sunder',
    roleTag: 'Anti-Air Slash',
    traits: ['air'],
    reasonFn: (name) => `Midair Oracle blades keep consistent Slash pressure on flying ${name}.`,
  },
  {
    id: 'variant-scythe-savage-bite',
    physicalType: 'Sunder',
    roleTag: 'Extended Reach',
    traits: ['horde', 'air', 'giant'],
    reasonFn: (name) => `Long-range Extend Bite slashes ${name} safely outside close-range hazards.`,
  },
  {
    id: 'variant-scythe-harvest-fang',
    physicalType: 'Sunder',
    roleTag: 'Survival Sustain',
    traits: ['sustain', 'horde'],
    reasonFn: () => 'Recovers HP on Cleave Fang hits — ideal durability for endurance missions.',
  },
  {
    id: 'long-blade-vampiric-blade',
    physicalType: 'Sunder',
    roleTag: 'HP Drain Slash',
    traits: ['sustain'],
    reasonFn: () => 'Drains HP on combo finishers to stay healthy through long Survival phases.',
  },
  {
    id: 'long-blade-falling-petal',
    physicalType: 'Sunder',
    roleTag: 'Zero Stance Burst',
    traits: ['giant', 'agile'],
    reasonFn: (name) => `Charged Zero Stance finisher punishes ${name}'s stagger and down states.`,
  },
];

/**
 * Recommends the top 3 real Blood Arts for any GE2RB mission based on target Aragami
 * physical weakpoints (Slash/Crush/Pierce), archetypes (flying, armored, agile, giant),
 * elemental vulnerabilities, and Survival/multi-target structure.
 */
export function recommendBloodArtsForMission(
  mission: Mission,
  aragamiById: Record<string, Aragami>,
  bloodArts: BloodArt[]
): BloodArtRecommendation[] {
  const targets = mission.targetIds.map((id) => aragamiById[id]).filter(Boolean);
  if (!targets.length || !bloodArts.length) return [];

  const baById = new Map(bloodArts.map((b) => [b.id, b]));
  const loadout = computeMissionLoadout(mission, aragamiById);
  const flagship = getFlagshipTarget(mission, aragamiById) || targets[0];
  const bestEl = loadout.bestElements[0]?.element;

  // Detect tactical mission traits from target archetypes & structure
  const hasAir = targets.some((a) => ['winged', 'drone', 'turret'].includes(a.archetype));
  const hasArmor = targets.some((a) => ['tank', 'scorpion', 'simian', 'croco'].includes(a.archetype));
  const hasAgile = targets.some((a) => ['lupine', 'dragon', 'avian', 'humanoid'].includes(a.archetype));
  const hasGiant = targets.some(
    (a) =>
      a.archetype === 'serpent' ||
      a.tags.includes('Deusphage') ||
      a.tags.includes('Psion') ||
      ['ouroboros', 'fallen-ouroboros', 'venus', 'world-closer', 'world-opener', 'crimson-orochi', 'orochi'].includes(
        a.id
      )
  );
  const isHorde = mission.isSurvival || targets.length >= 3;
  const hasStrongElementMatch = Boolean(
    loadout.bestElements[0] &&
      loadout.bestElements[0].weakCount === targets.length &&
      loadout.bestElements[0].resistCount === 0
  );

  // Score physical damage types by mission target counts + flagship priority
  const physScores: Record<PhysicalType, number> = { Sunder: 0, Crush: 0, Pierce: 0 };
  for (const pc of loadout.physicalCounts) {
    physScores[pc.type] += pc.count * 2;
  }
  for (const pt of flagship.physicalWeaknesses) {
    physScores[pt] += 3;
  }

  const scored: BloodArtRecommendation[] = [];
  for (const prof of CURATED_BLOOD_ART_PROFILES) {
    const art = baById.get(prof.id);
    if (!art) continue;

    let score = physScores[prof.physicalType] || 0;
    if (hasAir && prof.traits.includes('air')) score += 7;
    if (hasArmor && prof.traits.includes('armor')) score += 7;
    if (hasAgile && prof.traits.includes('agile')) score += 5;
    if (hasGiant && prof.traits.includes('giant')) score += 6;
    if (isHorde && prof.traits.includes('horde')) score += 4;
    if (mission.isSurvival && prof.traits.includes('sustain')) score += 7;
    if (hasStrongElementMatch && prof.traits.includes('elemental')) score += 2.5;
    if (prof.traits.includes('weakpoint')) score += 2;

    // Deterministic slight tie-breaker by mission seq so variety across similar missions feels natural
    score += ((mission.seq + prof.id.length) % 3) * 0.25;

    scored.push({
      art,
      physicalType: prof.physicalType,
      roleTag: prof.roleTag,
      reason: prof.reasonFn(flagship.name, bestEl),
      score,
    });
  }

  scored.sort((a, b) => b.score - a.score);

  // Pick top 3 ensuring distinct weapon classes so player sees diverse loadout options!
  const picked: BloodArtRecommendation[] = [];
  const usedWeapons = new Set<string>();
  for (const item of scored) {
    if (usedWeapons.has(item.art.weapon)) continue;
    picked.push(item);
    usedWeapons.add(item.art.weapon);
    if (picked.length === 3) break;
  }
  return picked;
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

  const baById = new Map(bloodArts.map((b) => [b.id, b]));
  const loadout = computeMissionLoadout(mission, aragamiById);
  const flagship = getFlagshipTarget(mission, aragamiById) || targets[0];
  const bestEl = loadout.bestElements[0]?.element;

  const hasAir = targets.some((a) => ['winged', 'drone', 'turret'].includes(a.archetype));
  const hasArmor = targets.some((a) => ['tank', 'scorpion', 'simian', 'croco'].includes(a.archetype));
  const hasAgile = targets.some((a) => ['lupine', 'dragon', 'avian', 'humanoid'].includes(a.archetype));
  const hasGiant = targets.some(
    (a) =>
      a.archetype === 'serpent' ||
      a.tags.includes('Deusphage') ||
      a.tags.includes('Psion') ||
      ['ouroboros', 'fallen-ouroboros', 'venus', 'world-closer', 'world-opener', 'crimson-orochi', 'orochi'].includes(
        a.id
      )
  );
  const isHorde = mission.isSurvival || targets.length >= 3;

  const bladeProfiles = CURATED_BLOOD_ART_PROFILES.filter((prof) => {
    const art = baById.get(prof.id);
    return art && art.weapon === blade;
  });

  if (!bladeProfiles.length) {
    const fallbackArt = bloodArts.find((b) => b.weapon === blade);
    if (!fallbackArt) return null;
    return {
      art: fallbackArt,
      physicalType: BLADE_WEAPON_MAP[blade].types[0],
      roleTag: fallbackArt.attackSlot || 'Combat Art',
      reason: `Matched to your equipped ${blade}.`,
      score: 1,
    };
  }

  const scored: BloodArtRecommendation[] = [];
  for (const prof of bladeProfiles) {
    const art = baById.get(prof.id)!;
    let score = 10;
    if (hasAir && prof.traits.includes('air')) score += 8;
    if (hasArmor && prof.traits.includes('armor')) score += 8;
    if (hasAgile && prof.traits.includes('agile')) score += 5;
    if (hasGiant && prof.traits.includes('giant')) score += 6;
    if (isHorde && prof.traits.includes('horde')) score += 4;
    if (mission.isSurvival && prof.traits.includes('sustain')) score += 8;
    if (prof.traits.includes('weakpoint')) score += 3;
    scored.push({
      art,
      physicalType: prof.physicalType,
      roleTag: prof.roleTag,
      reason: prof.reasonFn(flagship.name, bestEl),
      score,
    });
  }
  scored.sort((a, b) => b.score - a.score);
  return scored[0] || null;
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
      const bChoices: { type: PhysicalType; val: number | null }[] = [];
      if (bladeTypes.includes('Sunder')) bChoices.push({ type: 'Sunder', val: p.bladeSunder });
      if (bladeTypes.includes('Crush')) bChoices.push({ type: 'Crush', val: p.bladeCrush });
      if (bladeTypes.includes('Pierce')) bChoices.push({ type: 'Pierce', val: p.bladePierce });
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
    const gunHits = gunRows.filter((r) => (r.dmgPct ?? 0) >= 45).slice(0, 2);

    return {
      bladeHits: bladeHits.length ? bladeHits : bladeRows.slice(0, 2),
      bladeAvoid,
      gunHits: gun !== 'All' ? (gunHits.length ? gunHits : gunRows.slice(0, 1)) : [],
      stateUsed: chosenState.state,
    };
  }

  // Qualitative fallback
  const matched = aragami.weakpoints
    .filter((wp) => wp.types.some((t) => bladeTypes.includes(t)))
    .slice(0, 3)
    .map((wp) => ({
      part: wp.part,
      mode: 'Blade' as const,
      type: wp.types.find((t) => bladeTypes.includes(t)) || wp.types[0] || 'Sunder',
      dmgPct: null,
      multLabel: 'Weak',
    }));

  const matchedGun =
    gun !== 'All'
      ? aragami.weakpoints
          .filter((wp) => wp.types.some((t) => gunTypes.includes(t)))
          .slice(0, 2)
          .map((wp) => ({
            part: wp.part,
            mode: 'Gun' as const,
            type: wp.types.find((t) => gunTypes.includes(t)) || wp.types[0] || 'Pierce',
            dmgPct: null,
            multLabel: 'Weak',
          }))
      : [];

  return {
    bladeHits: matched.length ? matched : getTopHitSpotsForAragami(aragami),
    bladeAvoid: [],
    gunHits: matchedGun,
    stateUsed: 'Qualitative',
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
