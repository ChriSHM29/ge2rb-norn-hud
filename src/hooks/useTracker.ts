import { useEffect, useState } from 'react';

const STORAGE_KEY = 'ge2rb-norn-tracker-v1';

interface TrackerState {
  completedMissions: string[];
  farmingMaterials: string[];
}

export function useTracker() {
  const [state, setState] = useState<TrackerState>(() => {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (raw) {
        const parsed = JSON.parse(raw);
        return {
          completedMissions: Array.isArray(parsed.completedMissions) ? parsed.completedMissions : [],
          farmingMaterials: Array.isArray(parsed.farmingMaterials) ? parsed.farmingMaterials : [],
        };
      }
    } catch {
      // ignore corrupted storage
    }
    return { completedMissions: [], farmingMaterials: [] };
  });

  useEffect(() => {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(state));
    } catch {
      // ignore storage quota errors
    }
  }, [state]);

  const toggleMission = (id: string) => {
    setState((prev) => ({
      ...prev,
      completedMissions: prev.completedMissions.includes(id)
        ? prev.completedMissions.filter((m) => m !== id)
        : [...prev.completedMissions, id],
    }));
  };

  const toggleMaterial = (id: string) => {
    setState((prev) => ({
      ...prev,
      farmingMaterials: prev.farmingMaterials.includes(id)
        ? prev.farmingMaterials.filter((m) => m !== id)
        : [...prev.farmingMaterials, id],
    }));
  };

  return {
    completedSet: new Set(state.completedMissions),
    farmingSet: new Set(state.farmingMaterials),
    completedCount: state.completedMissions.length,
    farmingCount: state.farmingMaterials.length,
    toggleMission,
    toggleMaterial,
  };
}
