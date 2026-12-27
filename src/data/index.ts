import aragamiRaw from './aragami.json';
import missionsRaw from './missions.json';
import stagesRaw from './stages.json';
import materialsRaw from './materials.json';
import bloodArtsRaw from './bloodArts.json';
import skillsRaw from './skills.json';
import metaRaw from './meta.json';
import { Aragami, BloodArt, DatasetMeta, MaterialItem, Mission, Skill, Stage } from '../types';

export const ARAGAMI: Aragami[] = aragamiRaw as Aragami[];
export const MISSIONS: Mission[] = missionsRaw as Mission[];
export const STAGES: Stage[] = stagesRaw as Stage[];
export const MATERIALS: MaterialItem[] = materialsRaw as MaterialItem[];
export const BLOOD_ARTS: BloodArt[] = bloodArtsRaw as BloodArt[];
export const SKILLS: Skill[] = skillsRaw as Skill[];
export const META: DatasetMeta = metaRaw as DatasetMeta;

export const ARAGAMI_BY_ID: Record<string, Aragami> = Object.fromEntries(
  ARAGAMI.map((a) => [a.id, a])
);

export const STAGE_BY_ID: Record<string, Stage> = Object.fromEntries(
  STAGES.map((s) => [s.id, s])
);
