import React, { useEffect, useState } from 'react';
import { Aragami } from '../types';
import { ELEMENT_META, ElementIcon } from './TacticalIcons';

interface EnemyBannerProps {
  aragami: Aragami;
  extraCount?: number;
  size?: 'card' | 'drawer';
  onClick?: (e: React.MouseEvent) => void;
}

/**
 * In-game God Eater 2: Rage Burst style angled "ENEMY" cut-in face banner.
 * Prioritizes the authentic in-game face/eyes banner crop, with automatic
 * fallback to local Bandai Namco strip -> portrait -> styled NORN radar banner.
 */
export const EnemyBanner: React.FC<EnemyBannerProps> = ({
  aragami,
  extraCount = 0,
  size = 'card',
  onClick,
}) => {
  const candidates = [
    aragami.wikiBannerUrl,
    aragami.bannerImage,
    aragami.image,
    aragami.wikiImageUrl,
  ].filter((u): u is string => Boolean(u));

  const [idx, setIdx] = useState(0);

  useEffect(() => {
    setIdx(0);
  }, [aragami.id]);

  const currentSrc = candidates[idx] || '';
  const primaryEl =
    aragami.attackElements.find((e) => e !== 'None') ||
    aragami.weaknesses[0] ||
    'None';
  const elMeta = ELEMENT_META[primaryEl];

  const handleError = () => {
    if (idx + 1 < candidates.length) {
      setIdx((prev) => prev + 1);
    } else {
      setIdx(candidates.length);
    }
  };

  const containerHeight = size === 'drawer' ? 'h-24' : 'h-[82px]';
  const containerWidth = size === 'drawer' ? 'w-full sm:w-80' : 'w-full lg:w-[248px]';

  return (
    <div
      onClick={onClick}
      role={onClick ? 'button' : undefined}
      tabIndex={onClick ? 0 : undefined}
      onKeyDown={
        onClick
          ? (e) => {
              if (e.key === 'Enter' || e.key === ' ') {
                e.preventDefault();
                onClick(e as unknown as React.MouseEvent);
              }
            }
          : undefined
      }
      title={`${aragami.name} — Click to inspect Aragami dossier`}
      className={`group/banner relative shrink-0 select-none ${containerWidth} ${
        onClick ? 'cursor-pointer' : ''
      }`}
    >
      {/* Top-left iconic golden GE2RB "ENEMY" HUD header */}
      <div className="flex items-center justify-between px-1 mb-0.5">
        <div className="flex items-center gap-1.5">
          <span
            className="font-display text-[11px] font-bold uppercase tracking-[0.22em] text-[#F7D774] drop-shadow-[0_1px_4px_rgba(242,183,5,0.45)]"
            style={{ letterSpacing: '0.2em' }}
          >
            ENEMY
          </span>
          <span className="text-[10px] font-mono-num uppercase text-slate-400">
            {aragami.size === 'God Arc Soldier' ? 'SOLDIER' : aragami.size}
          </span>
        </div>
        {extraCount > 0 && (
          <span className="font-mono-num text-[10px] font-bold px-1.5 py-0.2 rounded bg-amber-500/20 text-amber-300 border border-amber-500/40">
            +{extraCount} MORE
          </span>
        )}
      </div>

      {/* Slanted / Chamfered Cut-in Face Frame */}
      <div
        className={`relative ${containerHeight} overflow-hidden rounded-r-md border-y border-r border-[#D9A74A]/45 bg-[#0A0F16] shadow-[0_6px_18px_rgba(0,0,0,0.55)] transition-all group-hover/banner:border-[#F2B705]/90`}
        style={{
          clipPath: 'polygon(14px 0%, 100% 0%, 100% 100%, 0% 100%, 0% 76%)',
        }}
      >
        {/* Warm HUD golden edge strip */}
        <div
          className="pointer-events-none absolute inset-y-0 left-0 w-1.5 z-20"
          style={{
            background: `linear-gradient(180deg, #F2B705 0%, ${elMeta.color} 100%)`,
          }}
        />

        {currentSrc ? (
          <img
            src={currentSrc}
            alt={aragami.name}
            loading="lazy"
            referrerPolicy="no-referrer"
            onError={handleError}
            className="w-full h-full object-cover object-center transition-transform duration-300 group-hover/banner:scale-105"
          />
        ) : (
          <div
            className="w-full h-full flex items-center justify-center gap-2 px-4"
            style={{
              background: `linear-gradient(115deg, ${elMeta.color}30 0%, #0E1520 75%)`,
            }}
          >
            <ElementIcon element={primaryEl} className="w-6 h-6" />
            <span className="font-display font-bold text-sm text-slate-200">{aragami.jpName}</span>
          </div>
        )}

        {/* Subtle GE2RB HUD horizontal scanline + dark readability scrim */}
        <div
          className="pointer-events-none absolute inset-0 z-10"
          style={{
            backgroundImage:
              'linear-gradient(to top, rgba(8,12,18,0.88) 0%, rgba(8,12,18,0.18) 46%, rgba(8,12,18,0.08) 100%), repeating-linear-gradient(to bottom, rgba(255,255,255,0.03) 0px, rgba(255,255,255,0.03) 1px, transparent 1px, transparent 3px)',
          }}
        />

        {/* Target Name & Attack Element Tag inside bottom bar */}
        <div className="absolute inset-x-0 bottom-0 z-20 px-3 py-1 flex items-center justify-between gap-2">
          <span className="font-display font-bold text-[13px] tracking-wide text-white drop-shadow-[0_1px_3px_rgba(0,0,0,0.95)] truncate">
            {aragami.name}
          </span>
          <ElementIcon element={primaryEl} className="w-3.5 h-3.5 shrink-0 drop-shadow" />
        </div>
      </div>
    </div>
  );
};
