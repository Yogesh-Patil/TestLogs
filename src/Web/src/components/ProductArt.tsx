type ProductArtProps = {
  category: string
  sku: string
  compact?: boolean
}

function CategoryGlyph({ category }: { category: string }) {
  switch (category) {
    case 'Kitchen':
      return (
        <g>
          <path d="M22 44h44v12a14 14 0 0 1-14 14H36a14 14 0 0 1-14-14V44Z" />
          <path d="M14 44h60" />
          <path d="M36 34c0-6 6-6 6-12M52 34c0-6 6-6 6-12" />
          <path d="M66 50h10a8 8 0 0 1 0 16h-7" />
        </g>
      )
    case 'Cleaning':
      return (
        <g>
          <path d="M38 44h22v26H38z" />
          <path d="M43 44V28h12v16" />
          <path d="M49 28V18" />
          <path d="M49 18h16M55 18l-4 8M61 18l3 8" />
          <path d="M33 56h32" />
        </g>
      )
    case 'Climate':
      return (
        <g>
          <circle cx="46" cy="50" r="22" />
          <circle cx="46" cy="50" r="4" />
          <path d="M46 28c8 6 8 16 0 22M46 72c-8-6-8-16 0-22M24 50c6-8 16-8 22 0M68 50c-6 8-16 8-22 0" />
          <path d="M68 74h8M64 80h12" />
        </g>
      )
    case 'Lighting':
      return (
        <g>
          <path d="M30 40l16-20h12l14 20H30Z" />
          <path d="M40 40v18M54 40v18" />
          <path d="M46 58v16M34 80h24" />
          <path d="M24 70l-6 6M68 70l6 6M22 54h-8M70 54h8" />
        </g>
      )
    case 'Laundry':
      return (
        <g>
          <rect x="22" y="28" width="48" height="46" rx="5" />
          <path d="M22 40h48" />
          <circle cx="31" cy="34" r="1.8" />
          <path d="M32 54c6 8 12-8 18 0s10-4 14 2" />
          <path d="M32 64c6 8 12-8 18 0s10-4 14 2" />
        </g>
      )
    default:
      return (
        <g>
          <rect x="24" y="36" width="44" height="16" rx="3" />
          <rect x="30" y="52" width="44" height="16" rx="3" />
          <path d="M32 44h12M38 60h12" />
          <path d="M68 30v10M63 35h10" />
        </g>
      )
  }
}

export function ProductArt({ category, sku, compact = false }: ProductArtProps) {
  const number = sku.split('-').pop() ?? sku
  return (
    <div
      className={`product-art ${compact ? 'is-compact' : ''}`}
      data-category={category}
      aria-hidden="true"
    >
      <span className="art-sku">{sku}</span>
      <span className="art-index">{number}</span>
      <svg
        className="art-glyph"
        viewBox="0 0 92 100"
        fill="none"
        stroke="currentColor"
        strokeWidth="2.6"
        strokeLinecap="round"
        strokeLinejoin="round"
      >
        <CategoryGlyph category={category} />
      </svg>
    </div>
  )
}
