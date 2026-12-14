"use client";

import { useDirection } from "@/components/foundations/direction/direction";
import type { ComponentType, HTMLAttributes, ReactNode, Ref } from "react";
import { useEffect, useRef, useState, useSyncExternalStore } from "react";
import { createPortal } from "react-dom";
import { Bell, CircleAlert, CircleCheck, Info } from "lucide-react";
import { Button, type ButtonProps } from "@/components/base/buttons/button";
import { CloseButton } from "@/components/base/buttons/close-button";
import { cx, sortCx } from "@/utils/cx";

/**
 * BoardUI Notification, adapted for the Certael console:
 *
 * - Enter and exit run as CSS keyframes (`toast-enter` / `toast-exit` in
 *   globals.css) instead of motion/react. Motion's popLayout mode injects an
 *   inline <style> element, which the console Content-Security-Policy
 *   (default-src 'self') blocks.
 * - Status icons are lucide glyphs, the console's single icon family.
 * - The avatar visual is dropped; the console only shows status toasts.
 */

export type NotificationStatus = "neutral" | "information" | "success" | "error";

export type NotificationPosition = "top-end" | "bottom-end" | "bottom-start" | "top-start";

type IconComponent = ComponentType<{ className?: string; "aria-hidden"?: boolean | "true" | "false" }>;

export type NotificationAction = {
  label: ReactNode;
  onClick?: () => void;
  variant?: ButtonProps["variant"];
};

export interface NotificationProps extends Omit<HTMLAttributes<HTMLDivElement>, "title"> {
  title: ReactNode;
  description?: ReactNode;
  status?: NotificationStatus;
  icon?: IconComponent;
  actions?: NotificationAction[];
  dismissible?: boolean;
  closeLabel?: string;
  /** Called after the exit animation completes. */
  onDismiss?: () => void;
  /** Dismiss automatically after this many milliseconds. */
  autoDismissDuration?: number;
  /** Hold the countdown, e.g. while the pointer or focus is in the stack. */
  paused?: boolean;
  /** Dismiss from outside: plays the exit animation, then calls `onDismiss`. */
  dismissed?: boolean;
  ref?: Ref<HTMLDivElement>;
}

const STATUS_ICON: Record<NotificationStatus, IconComponent> = {
  neutral: Bell,
  information: Info,
  success: CircleCheck,
  error: CircleAlert,
};

const styles = sortCx({
  card: [
    "relative flex w-full items-start gap-3 overflow-hidden p-4 pe-11",
    "rounded-2xl border border-border-button-default",
    "bg-background-overlay shadow-dropdown",
  ].join(" "),
  visual: "relative flex size-8 shrink-0 items-center justify-center rounded-full",
  content: "flex min-w-0 flex-1 flex-col gap-1",
  title: "text-body-medium text-text-primary",
  description: "text-body-regular text-text-secondary",
  actions: "mt-1.5 flex flex-wrap items-center gap-2",
  close: "absolute top-3 end-3",
  status: {
    neutral: "bg-background-secondary-default text-text-secondary",
    information: "bg-notification-information-background text-notification-information-foreground",
    success: "bg-notification-success-background text-notification-success-foreground",
    error: "bg-notification-error-background text-notification-error-foreground",
  },
});

const VIEWPORT_POSITION = {
  "top-start": "top-3 start-3 items-start sm:top-6 sm:start-6",
  "top-end": "top-3 end-3 items-end sm:top-6 sm:end-6",
  "bottom-start": "bottom-3 start-3 items-start sm:bottom-6 sm:start-6",
  "bottom-end": "end-3 bottom-3 items-end sm:end-6 sm:bottom-16",
} satisfies Record<NotificationPosition, string>;

const subscribeToHydration = () => () => {};

export function Notification({
  title,
  description,
  status = "neutral",
  icon,
  actions,
  dismissible = true,
  closeLabel = "Dismiss notification",
  onDismiss,
  autoDismissDuration,
  paused = false,
  dismissed: dismissedProp = false,
  className,
  ref,
  role,
  ...props
}: NotificationProps) {
  const [dismissedState, setDismissed] = useState(false);
  const dismissed = dismissedProp || dismissedState;
  const Icon = icon ?? STATUS_ICON[status];
  const timed = Boolean(autoDismissDuration && autoDismissDuration > 0);
  const remaining = useRef(autoDismissDuration ?? 0);
  const onDismissRef = useRef(onDismiss);
  onDismissRef.current = onDismiss;

  useEffect(() => {
    if (!timed || dismissed || paused) return;
    const startedAt = performance.now();
    const timer = window.setTimeout(() => setDismissed(true), remaining.current);
    return () => {
      window.clearTimeout(timer);
      remaining.current = Math.max(0, remaining.current - (performance.now() - startedAt));
    };
  }, [timed, paused, dismissed]);

  // The exit keyframe runs for 160ms; a timer (rather than animationend)
  // also covers reduced motion and browsers that skip the animation.
  useEffect(() => {
    if (!dismissed) return;
    const timer = window.setTimeout(() => onDismissRef.current?.(), 170);
    return () => window.clearTimeout(timer);
  }, [dismissed]);

  return (
    <div
      ref={ref}
      role={role ?? (status === "error" ? "alert" : "status")}
      className={cx(styles.card, dismissed ? "toast-exit" : "toast-enter", className)}
      {...props}
    >
      <span className={cx(styles.visual, styles.status[status])}>
        <Icon className="size-4" aria-hidden />
      </span>
      <div className={styles.content}>
        <p className={cx(styles.title, "m-0")}>{title}</p>
        {description ? <p className={cx(styles.description, "m-0")}>{description}</p> : null}
        {actions?.length ? (
          <div className={styles.actions}>
            {actions.map((action, index) => (
              <Button key={index} size="small" variant={action.variant ?? "secondary"} onClick={action.onClick}>
                {action.label}
              </Button>
            ))}
          </div>
        ) : null}
      </div>
      {dismissible ? (
        <CloseButton size="sm" aria-label={closeLabel} onClick={() => setDismissed(true)} className={styles.close} />
      ) : null}
    </div>
  );
}

export interface NotificationViewportProps extends HTMLAttributes<HTMLDivElement> {
  position?: NotificationPosition;
}

/** Fixed region the toast stack renders into, portalled to <body>. */
export function NotificationViewport({ children, position = "bottom-end", className, ...props }: NotificationViewportProps) {
  const direction = useDirection();
  const mounted = useSyncExternalStore(subscribeToHydration, () => true, () => false);
  if (!mounted || typeof document === "undefined") return null;
  return createPortal(
    <div
      dir={direction}
      className={cx(
        "pointer-events-none fixed z-100 flex w-[min(400px,calc(100vw-24px))] flex-col gap-3 [&>*]:pointer-events-auto",
        VIEWPORT_POSITION[position],
        className,
      )}
      {...props}
    >
      {children}
    </div>,
    document.body,
  );
}
