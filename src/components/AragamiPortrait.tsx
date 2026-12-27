import React, { useState } from 'react';
import { Aragami } from '../types';
import { ELEMENT_META, ElementIcon } from './TacticalIcons';

const ARCHETYPE_PATHS: Record<string, string> = {
  lupine:
    'M30 74 L38 56 L26 42 L34 26 L44 35 L58 31 L70 22 L76 34 L86 30 L82 46 L94 56 L86 74 L74 74 L72 60 L54 62 L46 74 Z',
  simian:
    'M28 76 L24 54 L34 34 L46 24 L62 24 L76 34 L86 52 L82 76 L68 76 L66 60 L44 60 L42 76 Z',
  winged:
    'M55 18 L63 34 L94 28 L78 52 L88 74 L62 66 L55 82 L48 66 L22 74 L32 52 L16 28 L47 34 Z',
  tank:
    'M18 66 L24 44 L38 30 L72 30 L86 44 L92 66 L82 76 L28 76 Z M36 22 L48 22 L48 30 L36 30 Z M62 22 L74 22 L74 30 L62 30 Z',
  scorpion:
    'M22 66 L34 46 L52 44 L66 30 L82 22 L90 34 L76 46 L86 64 L72 74 L58 62 L38 74 Z',
  dragon:
    'M20 74 L36 52 L32 32 L48 18 L64 26 L88 22 L76 44 L90 62 L72 76 L54 66 L36 76 Z',
  serpent:
    'M26 76 C22 54, 42 48, 38 32 C34 18, 56 14, 66 24 C78 36, 58 46, 70 58 C80 68, 88 54, 86 38 L92 66 C86 80, 62 82, 48 72 Z',
  aquatic:
    'M16 54 L34 34 L62 30 L84 42 L96 34 L90 54 L96 72 L82 64 L58 72 L30 68 Z',
  croco:
    'M14 58 L30 42 L52 38 L78 44 L96 52 L78 62 L66 72 L46 66 L28 72 Z',
  avian:
    'M55 20 L66 36 L94 42 L74 56 L78 78 L55 66 L32 78 L36 56 L16 42 L44 36 Z',
  humanoid:
    'M46 20 L64 20 L68 34 L82 44 L76 58 L66 52 L70 78 L58 78 L55 60 L52 78 L40 78 L44 52 L34 58 L28 44 L42 34 Z',
  soldier:
    'M44 18 L66 18 L70 32 L86 38 L82 54 L68 50 L72 80 L58 80 L55 60 L52 80 L38 80 L42 50 L28 54 L24 38 L40 32 Z',
  turret:
    'M55 18 L74 36 L68 62 L82 78 L28 78 L42 62 L36 36 Z',
  drone:
    'M55 18 L76 40 L64 56 L72 76 L55 64 L38 76 L46 56 L34 40 Z',
  beast:
    'M24 68 L32 46 L48 36 L68 34 L84 44 L86 68 L74 68 L70 54 L44 56 L38 68 Z',
};

interface AragamiPortraitProps {
  aragami: Aragami;
  size?: 'xs' | 'sm' | 'md' | 'lg';
  className?: string;
}

export const AragamiPortrait: React.FC<AragamiPortraitProps> = ({
  aragami,
  size = 'md',
  className = '',
}) => {
  // Tier 1: Local official Bandai Namco image -> Tier 2: Wiki image URL -> Tier 3: NORN Tactical Archetype SVG
  const initialSrc = aragami.image || aragami.wikiImageUrl || '';
  const [src, setSrc] = useState<string>(initialSrc);
  const [failed, setFailed] = useState<boolean>(!initialSrc);

  // Reset if aragami changes
  React.useEffect(() => {
    const next = aragami.image || aragami.wikiImageUrl || '';
    setSrc(next);
    setFailed(!next);
  }, [aragami.id, aragami.image, aragami.wikiImageUrl]);

  const primaryEl =
    aragami.attackElements.find((e) => e !== 'None') ||
    aragami.weaknesses[0] ||
    'None';
  const elMeta = ELEMENT_META[primaryEl];

  const handleError = () => {
    if (src === aragami.image && aragami.wikiImageUrl) {
      setSrc(aragami.wikiImageUrl);
    } else if (src.includes('/scale-to-width-down/')) {
      setSrc(src.split('/scale-to-width-down/')[0]);
    } else {
      setFailed(true);
    }
  };

  const sizeClass =
    size === 'xs'
      ? 'w-9 h-9 rounded'
      : size === 'sm'
      ? 'w-12 h-12 rounded-md'
      : size === 'md'
      ? 'w-full h-40 rounded-t-lg'
      : 'w-full h-56 rounded-lg';

  const path = ARCHETYPE_PATHS[aragami.archetype] || ARCHETYPE_PATHS.lupine;

  const isLocalBanner = Boolean(aragami.image && src === aragami.image);

  if (!failed && src) {
    return (
      <div
        className={`relative overflow-hidden border border-slate-800/80 flex items-center justify-center shrink-0 ${sizeClass} ${className}`}
        style={
          !isLocalBanner
            ? {
                background: `radial-gradient(circle at 50% 48%, ${elMeta.color}1E 0%, #0B1017 75%)`,
              }
            : { backgroundColor: '#0c1118' }
        }
      >
        <img
          src={src}
          alt={aragami.name}
          loading="lazy"
          referrerPolicy="no-referrer"
          onError={handleError}
          className={`w-full h-full ${
            isLocalBanner
              ? 'object-cover object-center'
              : size === 'xs' || size === 'sm'
              ? 'object-contain p-0.5'
              : 'object-contain p-2'
          }`}
        />
        {(size === 'md' || size === 'lg') && (
          <div className="pointer-events-none absolute inset-x-0 bottom-0 h-12 bg-gradient-to-t from-[#111720] via-[#111720]/45 to-transparent" />
        )}
      </div>
    );
  }

  // Tier 3: Bespoke NORN Tactical Radar Silhouette Portrait (never broken!)
  return (
    <div
      className={`relative overflow-hidden border border-slate-700/70 flex items-center justify-center shrink-0 select-none ${sizeClass} ${className}`}
      style={{
        background: `radial-gradient(circle at 50% 42%, ${elMeta.color}28 0%, #0e141e 72%)`,
      }}
      title={`${aragami.name} — NORN Tactical Silhouette`}
    >
      {/* Subtle radar rings */}
      <svg
        viewBox="0 0 110 96"
        className="w-full h-full"
        preserveAspectRatio="xMidYMid meet"
        aria-hidden="true"
      >
        <circle
          cx="55"
          cy="48"
          r="38"
          fill="none"
          stroke={elMeta.color}
          strokeOpacity="0.18"
          strokeDasharray="3 3"
          strokeWidth="1"
        />
        <circle
          cx="55"
          cy="48"
          r="24"
          fill="none"
          stroke={elMeta.color}
          strokeOpacity="0.14"
          strokeWidth="0.8"
        />
        <line x1="12" y1="48" x2="98" y2="48" stroke={elMeta.color} strokeOpacity="0.12" strokeWidth="0.7" />
        <line x1="55" y1="8" x2="55" y2="88" stroke={elMeta.color} strokeOpacity="0.12" strokeWidth="0.7" />
        <path
          d={path}
          fill={elMeta.color}
          fillOpacity="0.24"
          stroke={elMeta.color}
          strokeOpacity="0.85"
          strokeWidth="1.8"
          strokeLinejoin="round"
        />
      </svg>

      {(size === 'md' || size === 'lg') && (
        <>
          <div className="absolute top-2 left-2.5 flex items-center gap-1.5 text-[10px] font-mono-num uppercase tracking-wider text-slate-300/80 bg-[#0b0f15]/75 px-1.5 py-0.5 rounded border border-slate-700/60">
            <ElementIcon element={primaryEl} className="w-3 h-3" />
            <span>{aragami.size}</span>
          </div>
          {aragami.jpName && (
            <div className="absolute bottom-2 right-2.5 text-[11px] font-medium text-slate-300/75 bg-[#0b0f15]/75 px-1.5 py-0.5 rounded">
              {aragami.jpName}
            </div>
          )}
        </>
      )}
    </div>
  );
};
