import React from 'react';
import { ElementType, PhysicalType } from '../types';

export const ELEMENT_META: Record<
  ElementType,
  {
    label: string;
    short: string;
    color: string;
    bgWeak: string;
    borderWeak: string;
    textWeak: string;
    bgAttack: string;
    borderAttack: string;
    textAttack: string;
    glow: string;
  }
> = {
  Blaze: {
    label: 'Blaze',
    short: 'BLZ',
    color: '#FF5A26',
    bgWeak: 'bg-[#FF5A26]/20',
    borderWeak: 'border-[#FF5A26]/65',
    textWeak: 'text-[#FF845B]',
    bgAttack: 'bg-[#FF5A26]/12',
    borderAttack: 'border-[#FF5A26]/45',
    textAttack: 'text-[#FFA182]',
    glow: 'shadow-[0_0_12px_rgba(255,90,38,0.28)]',
  },
  Freeze: {
    label: 'Freeze',
    short: 'FRZ',
    color: '#38D4F5',
    bgWeak: 'bg-[#38D4F5]/18',
    borderWeak: 'border-[#38D4F5]/65',
    textWeak: 'text-[#73E5FF]',
    bgAttack: 'bg-[#38D4F5]/10',
    borderAttack: 'border-[#38D4F5]/45',
    textAttack: 'text-[#9DEEFF]',
    glow: 'shadow-[0_0_12px_rgba(56,212,245,0.26)]',
  },
  Spark: {
    label: 'Spark',
    short: 'SPK',
    color: '#FACC15',
    bgWeak: 'bg-[#FACC15]/18',
    borderWeak: 'border-[#FACC15]/65',
    textWeak: 'text-[#FDE047]',
    bgAttack: 'bg-[#FACC15]/10',
    borderAttack: 'border-[#FACC15]/45',
    textAttack: 'text-[#FEF08A]',
    glow: 'shadow-[0_0_12px_rgba(250,204,21,0.26)]',
  },
  Divine: {
    label: 'Divine',
    short: 'DIV',
    color: '#C084FC',
    bgWeak: 'bg-[#C084FC]/20',
    borderWeak: 'border-[#C084FC]/65',
    textWeak: 'text-[#D8B4FE]',
    bgAttack: 'bg-[#C084FC]/10',
    borderAttack: 'border-[#C084FC]/45',
    textAttack: 'text-[#E9D5FF]',
    glow: 'shadow-[0_0_12px_rgba(192,132,252,0.28)]',
  },
  None: {
    label: 'Physical',
    short: 'NON',
    color: '#94A3B8',
    bgWeak: 'bg-slate-700/35',
    borderWeak: 'border-slate-500/50',
    textWeak: 'text-slate-300',
    bgAttack: 'bg-slate-800/60',
    borderAttack: 'border-slate-600/50',
    textAttack: 'text-slate-400',
    glow: '',
  },
};

export const PHYSICAL_META: Record<
  PhysicalType,
  {
    label: string;
    short: string;
    weapons: string;
    color: string;
    bg: string;
    border: string;
    text: string;
  }
> = {
  Sunder: {
    label: 'Slash (Sunder)',
    short: 'SLASH',
    weapons: 'Long Blade · Variant Scythe · Short Blade',
    color: '#FB7185',
    bg: 'bg-[#FB7185]/16',
    border: 'border-[#FB7185]/60',
    text: 'text-[#FDA4AF]',
  },
  Crush: {
    label: 'Crushing',
    short: 'CRUSH',
    weapons: 'Boost Hammer · Buster Blade · Blast Gun',
    color: '#F59E0B',
    bg: 'bg-[#F59E0B]/16',
    border: 'border-[#F59E0B]/60',
    text: 'text-[#FCD34D]',
  },
  Pierce: {
    label: 'Piercing',
    short: 'PIERCE',
    weapons: 'Charge Spear · Short Blade · Sniper / Assault',
    color: '#34D399',
    bg: 'bg-[#34D399]/16',
    border: 'border-[#34D399]/60',
    text: 'text-[#6EE7B7]',
  },
};

export const ElementIcon: React.FC<{ element: ElementType; className?: string }> = ({
  element,
  className = 'w-4 h-4',
}) => {
  switch (element) {
    case 'Blaze':
      return (
        <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
          <path
            d="M12.5 2C12.5 2 17.5 6.1 17.5 11.2C17.5 12.6 17.0 13.8 16.3 14.8C16.8 13.4 16.5 11.8 15.3 10.7C15.3 10.7 15.2 13.1 13.4 14.3C14.1 12.1 13.1 9.6 11.3 8.1C11.5 10.2 10.5 11.9 9.1 13.0C8.4 11.9 8.4 10.3 8.8 9.2C7.0 10.6 6.2 12.6 6.5 14.8C7.0 18.6 10.1 21.3 13.8 21.0C17.6 20.6 20.2 17.3 20.0 13.4C19.8 8.3 15.7 4.2 12.5 2Z"
            fill="#FF5A26"
          />
          <path
            d="M12.2 13.2C11.2 14.6 10.4 15.7 10.7 17.4C11.0 18.9 12.3 19.8 13.7 19.6C15.1 19.3 15.9 18.0 15.7 16.5C15.5 15.0 13.9 14.1 12.2 13.2Z"
            fill="#FFD166"
          />
        </svg>
      );
    case 'Freeze':
      return (
        <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
          <path
            d="M12 2V22M2 12H22M4.93 4.93L19.07 19.07M19.07 4.93L4.93 19.07"
            stroke="#38D4F5"
            strokeWidth="2"
            strokeLinecap="round"
          />
          <path
            d="M12 6L9.8 3.8M12 6L14.2 3.8M12 18L9.8 20.2M12 18L14.2 20.2M6 12L3.8 9.8M6 12L3.8 14.2M18 12L20.2 9.8M18 12L20.2 14.2"
            stroke="#BAE6FD"
            strokeWidth="1.8"
            strokeLinecap="round"
          />
          <polygon points="12,8.8 15.2,12 12,15.2 8.8,12" fill="#38D4F5" stroke="#E0F7FE" strokeWidth="1" />
        </svg>
      );
    case 'Spark':
      return (
        <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
          <path
            d="M13.6 2L4.5 13.2H11.2L9.8 22L19.5 10.4H12.7L13.6 2Z"
            fill="#FACC15"
            stroke="#FEF9C3"
            strokeWidth="1.2"
            strokeLinejoin="round"
          />
        </svg>
      );
    case 'Divine':
      return (
        <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
          <circle cx="12" cy="12" r="8.5" stroke="#C084FC" strokeWidth="1.4" strokeDasharray="3 2" opacity="0.8" />
          <path
            d="M12 2.2L14.3 9.7L21.8 12L14.3 14.3L12 21.8L9.7 14.3L2.2 12L9.7 9.7L12 2.2Z"
            fill="#C084FC"
            stroke="#F3E8FF"
            strokeWidth="1"
            strokeLinejoin="round"
          />
          <circle cx="12" cy="12" r="2.1" fill="#FAF5FF" />
        </svg>
      );
    default:
      return (
        <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
          <circle cx="12" cy="12" r="7.5" stroke="#94A3B8" strokeWidth="1.8" />
          <path d="M7.5 16.5L16.5 7.5" stroke="#94A3B8" strokeWidth="1.8" strokeLinecap="round" />
        </svg>
      );
  }
};

export const PhysicalIcon: React.FC<{ type: PhysicalType; className?: string }> = ({
  type,
  className = 'w-4 h-4',
}) => {
  switch (type) {
    case 'Sunder':
      return (
        <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
          <path
            d="M19.5 3.5C15.2 4.6 10.6 8.3 7.6 13.4L5.5 15.5L8.5 18.5L10.6 16.4C15.7 13.4 19.4 8.8 20.5 4.5L19.5 3.5Z"
            fill="#FB7185"
            fillOpacity="0.25"
            stroke="#FB7185"
            strokeWidth="1.8"
            strokeLinejoin="round"
          />
          <path d="M4 20L8.2 15.8" stroke="#FDA4AF" strokeWidth="2.2" strokeLinecap="round" />
          <path d="M6.5 11.2L12.8 17.5" stroke="#FB7185" strokeWidth="1.8" strokeLinecap="round" />
        </svg>
      );
    case 'Crush':
      return (
        <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
          <path
            d="M14.5 3.5L20.5 9.5L16.2 13.8L10.2 7.8L14.5 3.5Z"
            fill="#F59E0B"
            fillOpacity="0.3"
            stroke="#F59E0B"
            strokeWidth="1.8"
            strokeLinejoin="round"
          />
          <path d="M12.5 11.5L4.5 19.5" stroke="#FCD34D" strokeWidth="2.4" strokeLinecap="round" />
          <path
            d="M17.5 17.5L19.5 19.5M19 14.5H21.5M14.5 19V21.5"
            stroke="#F59E0B"
            strokeWidth="1.6"
            strokeLinecap="round"
          />
        </svg>
      );
    case 'Pierce':
      return (
        <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
          <path
            d="M20.5 3.5L13.5 6.8L17.2 10.5L20.5 3.5Z"
            fill="#34D399"
            stroke="#6EE7B7"
            strokeWidth="1.4"
            strokeLinejoin="round"
          />
          <path d="M15.4 8.6L4 20" stroke="#34D399" strokeWidth="2.2" strokeLinecap="round" />
          <path d="M9.5 11.5L12.5 14.5" stroke="#6EE7B7" strokeWidth="1.8" strokeLinecap="round" />
        </svg>
      );
  }
};

export const ElementBadge: React.FC<{
  element: ElementType;
  variant?: 'weak' | 'attack' | 'resist';
  compact?: boolean;
}> = ({ element, variant = 'weak', compact = false }) => {
  const meta = ELEMENT_META[element];
  if (variant === 'resist') {
    return (
      <span
        title={`Resists ${meta.label}`}
        className={`inline-flex items-center gap-1 rounded border border-slate-600/70 bg-slate-800/80 text-slate-400 line-through decoration-slate-500/80 ${
          compact ? 'px-1.5 py-0.5 text-[11px]' : 'px-2 py-0.5 text-xs'
        } font-medium`}
      >
        <ElementIcon element={element} className={compact ? 'w-3 h-3 opacity-65' : 'w-3.5 h-3.5 opacity-65'} />
        <span>{compact ? meta.short : meta.label}</span>
      </span>
    );
  }

  const classes =
    variant === 'weak'
      ? `${meta.bgWeak} ${meta.borderWeak} ${meta.textWeak} ${meta.glow}`
      : `${meta.bgAttack} ${meta.borderAttack} ${meta.textAttack}`;

  return (
    <span
      title={variant === 'weak' ? `Weak to ${meta.label}` : `Attacks with ${meta.label}`}
      className={`inline-flex items-center gap-1 rounded border font-semibold tracking-wide ${classes} ${
        compact ? 'px-1.5 py-0.5 text-[11px]' : 'px-2 py-0.5 text-xs'
      }`}
    >
      <ElementIcon element={element} className={compact ? 'w-3.5 h-3.5' : 'w-3.5 h-3.5'} />
      <span>{compact ? meta.short : meta.label}</span>
    </span>
  );
};

export const PhysicalBadge: React.FC<{
  type: PhysicalType;
  compact?: boolean;
}> = ({ type, compact = false }) => {
  const meta = PHYSICAL_META[type];
  return (
    <span
      title={`${meta.label} damage (${meta.weapons})`}
      className={`inline-flex items-center gap-1 rounded border font-semibold ${meta.bg} ${meta.border} ${meta.text} ${
        compact ? 'px-1.5 py-0.5 text-[11px]' : 'px-2 py-0.5 text-xs'
      }`}
    >
      <PhysicalIcon type={type} className="w-3.5 h-3.5" />
      <span>{compact ? meta.short : meta.label}</span>
    </span>
  );
};

export const FenrirEmblem: React.FC<{ className?: string }> = ({ className = 'w-8 h-8' }) => (
  <svg viewBox="0 0 40 40" fill="none" className={className} aria-hidden="true">
    <polygon
      points="20,2 36,11 36,29 20,38 4,29 4,11"
      fill="#161D28"
      stroke="#E63946"
      strokeWidth="2"
    />
    <polygon
      points="20,6.5 31.5,13.2 31.5,26.8 20,33.5 8.5,26.8 8.5,13.2"
      fill="none"
      stroke="#F2B705"
      strokeWidth="1"
      opacity="0.65"
    />
    <path
      d="M12.5 25L16.2 13L20 19.5L23.8 13L27.5 25L20 29L12.5 25Z"
      fill="#E63946"
    />
    <path d="M16.5 22L20 16L23.5 22L20 25L16.5 22Z" fill="#0B0F15" />
  </svg>
);
