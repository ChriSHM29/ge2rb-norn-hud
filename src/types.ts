export type ElementType = 'Blaze' | 'Freeze' | 'Spark' | 'Divine' | 'None';
export type PhysicalType = 'Sunder' | 'Crush' | 'Pierce';

export interface Weakpoint {
  part: string;
  types: PhysicalType[];
}

export interface HitzonePart {
  part: string;
  gunCrush: number | null;
  gunPierce: number | null;
  bladeSunder: number | null;
  bladeCrush: number | null;
  bladePierce: number | null;
  blaze: number | null;
  freeze: number | null;
  spark: number | null;
  divine: number | null;
}

export interface HitzoneState {
  state: string;
  parts: HitzonePart[];
}

export interface StatusResistance {
  condition: string;
  resistance: string;
  increase: string;
  duration: string;
}

export interface Aragami {
  id: string;
  name: string;
  jpName: string;
  romaji: string;
  size: 'Small' | 'Medium' | 'Large' | 'God Arc Soldier';
  archetype: string;
  tags: string[];
  origin: string;
  minRank: number | null;
  attackElements: ElementType[];
  weaknesses: ElementType[];
  resistances: ElementType[];
  breakableParts: string[];
  weakpoints: Weakpoint[];
  physicalWeaknesses: PhysicalType[];
  itemPrefix: {
    en: string;
    jp: string;
  };
  drops: string[];
  relatedSpecies: string[];
  description: string;
  image: string;
  wikiImageUrl: string;
  bannerImage?: string;
  wikiBannerUrl?: string;
  hitzoneStates?: HitzoneState[];
  statusResistances?: StatusResistance[];
}

export interface MissionPhase {
  phase: number;
  rawTargets: string;
  targetIds: string[];
  fieldId: string;
  field: string;
  notes: string;
}

export interface Mission {
  id: string;
  seq: number;
  number: number | null;
  name: string;
  category: string;
  subGroup: string;
  rank: number | null;
  isStory: boolean;
  storyNumber: number | null;
  isSurvival: boolean;
  fieldId: string;
  field: string;
  notes: string;
  targetIds: string[];
  phases: MissionPhase[];
}

export interface StageSalvageItem {
  id: string;
  name: string;
  jpName: string;
  category: string;
  salePrice: number;
}

export interface StageSalvageNode {
  node: string;
  items: StageSalvageItem[];
}

export interface StageSalvageTier {
  tier: string;
  minRank: number;
  maxRank: number;
  nodes: StageSalvageNode[];
}

export interface Stage {
  id: string;
  name: string;
  jpName: string;
  altNames: string[];
  region: string;
  description: string;
  previewImage: string;
  mapImage: string;
  missionCount: number;
  salvageTiers: StageSalvageTier[];
}

export interface MaterialLocation {
  stageId: string;
  stageName: string;
  node: string;
  tier: string;
  minRank: number;
  maxRank: number;
}

export interface MaterialAragamiSource {
  aragamiId: string;
  aragamiName: string;
  size: string;
  prefixEn: string;
  prefixJp: string;
}

export interface MaterialItem {
  id: string;
  name: string;
  jpName: string;
  sourceType: 'Field Salvage' | 'Aragami Drop' | 'Field & Aragami';
  category: string;
  salePrice: number | null;
  locations: MaterialLocation[];
  aragamiSources: MaterialAragamiSource[];
}

export interface BloodArtRank {
  rank: string;
  label: string;
  unlockHint: string;
  pledge1: string;
  pledge2: string;
}

export interface BloodArt {
  id: string;
  weapon: string;
  damageStyle: string;
  attackSlot: string;
  name: string;
  jpName: string;
  description: string;
  ranks: BloodArtRank[];
}

export interface Skill {
  id: string;
  name: string;
  jpName: string;
  kind: 'Normal' | 'Burst' | 'Blood Rage' | 'Compound';
  category: string;
  effect: string;
  levelRange: string;
  offsetSkill: string;
  subSkills: string[];
  compoundTier: string;
}

export interface DatasetMeta {
  missionsCount: number;
  survivalCount: number;
  aragamiCount: number;
  aragamiWithLocalImages: number;
  aragamiWithWikiImages: number;
  aragamiWithWeaknesses: number;
  aragamiWithWeakpoints: number;
  stagesCount: number;
  stagesWithPreview: number;
  stagesWithMap: number;
  salvageStagesCount: number;
  materialsCount: number;
  bloodArtsCount: number;
  skillsCount: number;
}

export type ActiveTab = 'missions' | 'aragami' | 'stages' | 'materials' | 'blood-arts' | 'skills';
