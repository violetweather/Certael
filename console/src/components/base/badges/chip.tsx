import type { HTMLAttributes, Ref } from "react";
import { cx, sortCx } from "@/utils/cx";

/**
 * Figma source: Board UI → dashboard 1 "Chip" layers (status chips, delta
 * chips, price chips, role chips — e.g. nodes 3731:3273, 3731:3094, 3731:3280,
 * 3731:3055).
 *
 * Colored label chip. Three emphasis levels, all rounded radius/md (6px),
 * px 6:
 *
 *   bold    py 2, Body 1/Medium   (14/20/500) — status + percentage deltas
 *   subtle  py 4, Body 1/Medium   (14/20/500) — price chips
 *   caption py 4, Caption 1/Medium (12/16/500, tracking .15) — role tags
 *
 * Certael adaptation: the palette is the console status family (confirmed,
 * review, restriction, context) plus neutral and the accent. Each chip pairs
 * the status colour with a 12% tint and a hairline ring, and callers always
 * pass an icon and a text label so colour is never the only signal.
 */

type ChipVariant = "bold" | "subtle" | "caption";
/** Certael status family. Colour only reinforces the chip's text and icon. */
export type ChipColor = "confirmed" | "review" | "restriction" | "context" | "neutral" | "accent";

/** Text colour plus a 12% tint and a 35% hairline of the same status colour. */
export const CHIP_COLORS: Record<ChipColor, string> = {
  confirmed: "text-status-confirmed bg-status-confirmed/12 ring-status-confirmed/35",
  review: "text-status-review bg-status-review/12 ring-status-review/35",
  restriction: "text-status-restriction bg-status-restriction/12 ring-status-restriction/35",
  context: "text-status-context bg-status-context/12 ring-status-context/35",
  neutral: "text-text-secondary bg-background-secondary-default ring-separator-border-strong",
  accent: "text-accent-600 bg-accent-600/12 ring-accent-600/35",
};

export interface ChipProps extends HTMLAttributes<HTMLSpanElement> {
  variant?: ChipVariant;
  color?: ChipColor;
  ref?: Ref<HTMLSpanElement>;
}

const styles = sortCx({
  base: "inline-flex items-center justify-center gap-1 rounded-md px-1.5 whitespace-nowrap ring-1 ring-inset [&_svg]:size-3.5 [&_svg]:shrink-0",
  variant: {
    bold: "py-0.5 text-body-medium",
    subtle: "py-1 text-body-medium",
    caption: "py-1 text-caption-1-medium",
  },
  color: CHIP_COLORS,
});

export function Chip({
  variant = "bold",
  color = "neutral",
  className,
  ref,
  ...props
}: ChipProps) {
  return (
    <span
      ref={ref}
      className={cx(styles.base, styles.variant[variant], styles.color[color], className)}
      {...props}
    />
  );
}
