import React, { useEffect, useState } from 'react';
import {
  BookOpen,
  BookmarkCheck,
  CheckCircle2,
  Map as MapIcon,
  Package,
  Search,
  Shield,
  Sparkles,
  Swords,
} from 'lucide-react';
import {
  ARAGAMI,
  ARAGAMI_BY_ID,
  BLOOD_ARTS,
  MATERIALS,
  META,
  MISSIONS,
  SKILLS,
  STAGE_BY_ID,
  STAGES,
} from './data';
import { ActiveTab, BloodArt, Mission } from './types';
import { FenrirEmblem } from './components/TacticalIcons';
import { MissionsView } from './views/MissionsView';
import { AragamiView } from './views/AragamiView';
import { StagesView } from './views/StagesView';
import { MaterialsView } from './views/MaterialsView';
import { BloodArtsView } from './views/BloodArtsView';
import { SkillsView } from './views/SkillsView';
import { OverlayHudView } from './views/OverlayHudView';
import { BossHpBarView } from './views/BossHpBarView';
import { MissionDrawer } from './components/MissionDrawer';
import { AragamiDrawer } from './components/AragamiDrawer';
import { GlobalSearchModal } from './components/GlobalSearchModal';
import { useTracker } from './hooks/useTracker';

export default function App() {
  const modeParam =
    typeof window !== 'undefined'
      ? new URLSearchParams(window.location.search).get('mode')
      : null;

  if (modeParam === 'hpbar') {
    return <BossHpBarView />;
  }

  if (
    modeParam === 'overlay' ||
    (typeof window !== 'undefined' && window.location.pathname.endsWith('/overlay'))
  ) {
    return <OverlayHudView />;
  }

  return <NornDatabaseApp />;
}

function NornDatabaseApp() {
  const [activeTab, setActiveTab] = useState<ActiveTab>('missions');
  const [selectedMission, setSelectedMission] = useState<Mission | null>(null);
  const [selectedAragamiId, setSelectedAragamiId] = useState<string | null>(null);
  const [selectedStageId, setSelectedStageId] = useState<string>(STAGES[0]?.id || 'abandoned-city');
  const [focusedBloodArt, setFocusedBloodArt] = useState<BloodArt | null>(null);
  const [focusedSkillQuery, setFocusedSkillQuery] = useState<string>('');
  const [searchOpen, setSearchOpen] = useState(false);

  const { completedSet, farmingSet, completedCount, farmingCount, toggleMission, toggleMaterial } =
    useTracker();

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        setSearchOpen((prev) => !prev);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  const openStage = (stageId: string) => {
    setSelectedMission(null);
    setSelectedAragamiId(null);
    setSelectedStageId(stageId);
    setActiveTab('stages');
  };

  const openAragami = (arId: string) => {
    setSelectedMission(null);
    setSelectedAragamiId(arId);
  };

  const openMission = (mission: Mission) => {
    setSelectedAragamiId(null);
    setSelectedMission(mission);
  };

  const openBloodArt = (art: BloodArt) => {
    setSelectedMission(null);
    setSelectedAragamiId(null);
    setFocusedBloodArt(art);
    setActiveTab('blood-arts');
  };

  const openSkill = (skillName: string) => {
    setSelectedMission(null);
    setSelectedAragamiId(null);
    setFocusedSkillQuery(skillName);
    setActiveTab('skills');
  };

  const selectedAragami = selectedAragamiId ? ARAGAMI_BY_ID[selectedAragamiId] || null : null;

  const navItems: { id: ActiveTab; label: string; count: number; icon: React.ReactNode }[] = [
    { id: 'missions', label: 'Missions', count: META.missionsCount, icon: <Swords className="w-4 h-4" /> },
    { id: 'aragami', label: 'Aragami & Weaknesses', count: META.aragamiCount, icon: <Shield className="w-4 h-4" /> },
    { id: 'stages', label: 'Stages & Salvage', count: META.stagesCount, icon: <MapIcon className="w-4 h-4" /> },
    { id: 'materials', label: 'Materials', count: META.materialsCount, icon: <Package className="w-4 h-4" /> },
    { id: 'blood-arts', label: 'Blood Arts', count: META.bloodArtsCount, icon: <Sparkles className="w-4 h-4" /> },
    { id: 'skills', label: 'Skills', count: META.skillsCount, icon: <BookOpen className="w-4 h-4" /> },
  ];

  return (
    <div className="min-h-screen flex flex-col">
      {/* Top Fenrir NORN Terminal Header */}
      <header className="sticky top-0 z-30 bg-[#0B0F15]/92 backdrop-blur-md border-b border-[#243042]">
        <div className="max-w-[1440px] mx-auto px-4 sm:px-6">
          <div className="h-16 flex items-center justify-between gap-4">
            {/* Brand */}
            <div className="flex items-center gap-3 min-w-0">
              <FenrirEmblem className="w-9 h-9 shrink-0" />
              <div className="min-w-0">
                <div className="flex items-center gap-2">
                  <span className="font-display text-xl font-bold tracking-wider text-white leading-none">
                    NORN DATABASE
                  </span>
                  <span className="hidden sm:inline-block text-[10px] font-mono-num font-bold uppercase px-1.5 py-0.5 rounded bg-[#E63946]/20 text-[#FF7A85] border border-[#E63946]/45">
                    GE2: RAGE BURST
                  </span>
                </div>
                <p className="text-[11px] text-slate-400 truncate mt-0.5">
                  Fenrir Far East Branch · Blood Unit Tactical Field Compendium
                </p>
              </div>
            </div>

            {/* Global Search Trigger */}
            <button
              onClick={() => setSearchOpen(true)}
              className="hidden md:flex items-center justify-between gap-3 w-80 lg:w-96 px-3.5 py-2 rounded-lg bg-[#131922] hover:bg-[#192230] border border-[#2A374C] hover:border-slate-500 text-xs text-slate-400 transition-colors cursor-pointer"
            >
              <span className="inline-flex items-center gap-2">
                <Search className="w-3.5 h-3.5 text-[#E63946]" />
                Quick search missions, Aragami, materials...
              </span>
              <kbd className="font-mono-num text-[10px] px-1.5 py-0.5 rounded bg-[#0B0F15] border border-slate-700 text-slate-300">
                Ctrl K
              </kbd>
            </button>

            {/* Right Progress Counters */}
            <div className="flex items-center gap-2 shrink-0">
              <button
                onClick={() => setSearchOpen(true)}
                className="md:hidden p-2 rounded-lg bg-[#141B26] border border-[#263245] text-slate-300 cursor-pointer"
                aria-label="Open global search"
              >
                <Search className="w-4 h-4" />
              </button>

              <button
                onClick={() => setActiveTab('missions')}
                title="Cleared missions tracked in browser storage"
                className="hidden sm:inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg bg-[#141B26] border border-[#263245] text-xs hover:border-emerald-500/45 transition-colors cursor-pointer"
              >
                <CheckCircle2 className="w-3.5 h-3.5 text-emerald-400" />
                <span className="font-mono-num text-white font-semibold">{completedCount}</span>
                <span className="text-slate-500 font-mono-num">/ {META.missionsCount}</span>
              </button>

              <button
                onClick={() => setActiveTab('materials')}
                title="Pinned farming materials"
                className="inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg bg-[#141B26] border border-[#263245] text-xs hover:border-[#F2B705]/50 transition-colors cursor-pointer"
              >
                <BookmarkCheck className="w-3.5 h-3.5 text-[#F2B705]" />
                <span className="font-mono-num text-white font-semibold">{farmingCount}</span>
                <span className="hidden sm:inline text-slate-400">Pinned</span>
              </button>
            </div>
          </div>

          {/* Primary Module Navigation Tabs */}
          <nav className="flex items-center gap-1 overflow-x-auto pb-0 -mb-px" aria-label="Database sections">
            {navItems.map((tab) => {
              const active = activeTab === tab.id;
              return (
                <button
                  key={tab.id}
                  onClick={() => setActiveTab(tab.id)}
                  className={`relative px-4 py-3 text-sm font-display font-bold tracking-wide inline-flex items-center gap-2 whitespace-nowrap border-b-2 transition-colors cursor-pointer ${
                    active
                      ? 'border-[#E63946] text-white'
                      : 'border-transparent text-slate-400 hover:text-slate-200 hover:border-slate-700'
                  }`}
                >
                  <span className={active ? 'text-[#E63946]' : 'text-slate-500'}>{tab.icon}</span>
                  <span>{tab.label}</span>
                  <span
                    className={`font-mono-num text-[11px] px-1.5 py-0.2 rounded ${
                      active
                        ? 'bg-[#E63946]/20 text-[#FF858F]'
                        : 'bg-slate-800/90 text-slate-400'
                    }`}
                  >
                    {tab.count}
                  </span>
                </button>
              );
            })}
          </nav>
        </div>
      </header>

      {/* Main Content Workspace */}
      <main className="flex-1 max-w-[1440px] w-full mx-auto px-4 sm:px-6 py-6">
        {activeTab === 'missions' && (
          <MissionsView
            missions={MISSIONS}
            aragamiById={ARAGAMI_BY_ID}
            bloodArts={BLOOD_ARTS}
            stages={STAGES}
            completedSet={completedSet}
            onToggleComplete={toggleMission}
            onSelectMission={openMission}
            onSelectAragami={openAragami}
            onSelectBloodArt={openBloodArt}
          />
        )}

        {activeTab === 'aragami' && (
          <AragamiView aragami={ARAGAMI} onSelectAragami={openAragami} />
        )}

        {activeTab === 'stages' && (
          <StagesView
            stages={STAGES}
            missions={MISSIONS}
            selectedStageId={selectedStageId}
            onSelectStageId={setSelectedStageId}
            farmingSet={farmingSet}
            onToggleMaterial={toggleMaterial}
            onSelectMission={openMission}
          />
        )}

        {activeTab === 'materials' && (
          <MaterialsView
            materials={MATERIALS}
            stages={STAGES}
            missions={MISSIONS}
            aragamiById={ARAGAMI_BY_ID}
            farmingSet={farmingSet}
            onToggleMaterial={toggleMaterial}
            onSelectStage={openStage}
            onSelectAragami={openAragami}
            onSelectMission={openMission}
          />
        )}

        {activeTab === 'blood-arts' && (
          <BloodArtsView bloodArts={BLOOD_ARTS} focusedArt={focusedBloodArt} />
        )}

        {activeTab === 'skills' && (
          <SkillsView skills={SKILLS} initialSearch={focusedSkillQuery} />
        )}
      </main>

      {/* Subtle Footer */}
      <footer className="border-t border-[#1D2736] py-4 px-6 text-center text-[11px] text-slate-500">
        NORN Tactical Local Database · God Eater 2: Rage Burst ({META.missionsCount} Missions ·{' '}
        {META.aragamiCount} Aragami · {META.stagesCount} Stages · {META.materialsCount} Materials ·{' '}
        {META.bloodArtsCount} Blood Arts · {META.skillsCount} Skills) · Mission clears & farming pins stored locally in browser
      </footer>

      {/* Slide-Over Drawers & Omni-Search */}
      <MissionDrawer
        mission={selectedMission}
        aragamiById={ARAGAMI_BY_ID}
        bloodArts={BLOOD_ARTS}
        stageById={STAGE_BY_ID}
        isCompleted={selectedMission ? completedSet.has(selectedMission.id) : false}
        onToggleComplete={toggleMission}
        onSelectAragami={openAragami}
        onSelectStage={openStage}
        onSelectBloodArt={openBloodArt}
        onClose={() => setSelectedMission(null)}
      />

      <AragamiDrawer
        aragami={selectedAragami}
        missions={MISSIONS}
        allAragami={ARAGAMI}
        onSelectMission={openMission}
        onSelectAragami={openAragami}
        onClose={() => setSelectedAragamiId(null)}
      />

      <GlobalSearchModal
        open={searchOpen}
        onClose={() => setSearchOpen(false)}
        missions={MISSIONS}
        aragami={ARAGAMI}
        stages={STAGES}
        materials={MATERIALS}
        bloodArts={BLOOD_ARTS}
        skills={SKILLS}
        onSelectMission={openMission}
        onSelectAragami={openAragami}
        onSelectStage={openStage}
        onJumpMaterials={() => setActiveTab('materials')}
        onJumpBloodArts={() => setActiveTab('blood-arts')}
        onSelectSkill={openSkill}
      />
    </div>
  );
}
