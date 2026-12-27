import type { ReactNode } from "react";
import * as DialogPrimitive from "@radix-ui/react-dialog";
import * as DropdownMenuPrimitive from "@radix-ui/react-dropdown-menu";
import * as PopoverPrimitive from "@radix-ui/react-popover";
import * as SelectPrimitive from "@radix-ui/react-select";
import * as ToggleGroupPrimitive from "@radix-ui/react-toggle-group";
import * as TooltipPrimitive from "@radix-ui/react-tooltip";
import { Check, ChevronDown, X } from "lucide-react";
import { cn } from "@/lib/cn";

/* -------------------------------------------------------------------------- */
/* Tooltip (Radix)                                                            */
/* -------------------------------------------------------------------------- */

export function YgTooltipProvider({ children }: { children: ReactNode }) {
  return (
    <TooltipPrimitive.Provider delayDuration={260} skipDelayDuration={120}>
      {children}
    </TooltipPrimitive.Provider>
  );
}

export function YgTooltip({
  content,
  side = "top",
  children,
}: {
  content: string;
  side?: "top" | "right" | "bottom" | "left";
  children: ReactNode;
}) {
  return (
    <TooltipPrimitive.Root>
      <TooltipPrimitive.Trigger asChild>{children}</TooltipPrimitive.Trigger>
      <TooltipPrimitive.Portal>
        <TooltipPrimitive.Content
          side={side}
          sideOffset={6}
          className="yg-radix-pop z-50 rounded-full bg-foreground px-2.5 py-1 text-[11px] font-medium text-canvas shadow-[0_6px_18px_rgba(15,23,42,0.18)] select-none"
        >
          {content}
        </TooltipPrimitive.Content>
      </TooltipPrimitive.Portal>
    </TooltipPrimitive.Root>
  );
}

/* -------------------------------------------------------------------------- */
/* Select (Radix) — replaces native Windows <select>                          */
/* -------------------------------------------------------------------------- */

export interface SelectOption {
  value: string;
  label: string;
}

export function YgSelect({
  value,
  onValueChange,
  options,
  ariaLabel,
  className,
}: {
  value: string;
  onValueChange: (val: string) => void;
  options: SelectOption[];
  ariaLabel: string;
  className?: string;
}) {
  return (
    <SelectPrimitive.Root value={value} onValueChange={onValueChange}>
      <SelectPrimitive.Trigger
        aria-label={ariaLabel}
        className={cn(
          "inline-flex h-8 shrink-0 cursor-pointer items-center justify-between gap-1.5 rounded-lg border border-line bg-surface px-2.5 text-[12px] font-medium whitespace-nowrap text-secondary transition-colors duration-150 hover:border-line-strong hover:text-foreground focus-visible:outline-2 focus-visible:outline-accent data-[state=open]:border-accent data-[state=open]:text-foreground",
          className,
        )}
      >
        <SelectPrimitive.Value />
        <SelectPrimitive.Icon className="text-muted">
          <ChevronDown className="size-3.5" strokeWidth={1.9} />
        </SelectPrimitive.Icon>
      </SelectPrimitive.Trigger>

      <SelectPrimitive.Portal>
        <SelectPrimitive.Content
          position="popper"
          sideOffset={6}
          align="end"
          className="yg-radix-pop bento-card z-50 min-w-[132px] overflow-hidden rounded-[16px] border border-line p-1.5"
        >
          <SelectPrimitive.Viewport className="space-y-0.5">
            {options.map((opt) => (
              <SelectPrimitive.Item
                key={opt.value}
                value={opt.value}
                className="relative flex cursor-pointer items-center justify-between gap-3 rounded-[10px] px-2.5 py-1.5 text-[12px] font-medium text-foreground outline-none select-none data-[highlighted]:bg-subtle data-[state=checked]:bg-accent-soft data-[state=checked]:text-accent"
              >
                <SelectPrimitive.ItemText>{opt.label}</SelectPrimitive.ItemText>
                <SelectPrimitive.ItemIndicator>
                  <Check className="size-3.5 text-accent" strokeWidth={2.4} />
                </SelectPrimitive.ItemIndicator>
              </SelectPrimitive.Item>
            ))}
          </SelectPrimitive.Viewport>
        </SelectPrimitive.Content>
      </SelectPrimitive.Portal>
    </SelectPrimitive.Root>
  );
}

/* -------------------------------------------------------------------------- */
/* Segmented ToggleGroup (Radix)                                              */
/* -------------------------------------------------------------------------- */

export function YgToggleGroup({
  value,
  onValueChange,
  ariaLabel,
  className,
  children,
}: {
  value: string;
  onValueChange: (val: string) => void;
  ariaLabel: string;
  className?: string;
  children: ReactNode;
}) {
  return (
    <ToggleGroupPrimitive.Root
      type="single"
      value={value}
      onValueChange={(v) => {
        if (v) onValueChange(v);
      }}
      aria-label={ariaLabel}
      className={cn(
        "inline-flex h-8 shrink-0 items-center gap-0.5 rounded-[11px] bg-subtle/90 p-0.5",
        className,
      )}
    >
      {children}
    </ToggleGroupPrimitive.Root>
  );
}

export function YgToggleItem({
  value,
  ariaLabel,
  title,
  className,
  children,
}: {
  value: string;
  ariaLabel?: string;
  title?: string;
  className?: string;
  children: ReactNode;
}) {
  return (
    <ToggleGroupPrimitive.Item
      value={value}
      aria-label={ariaLabel}
      title={title}
      className={cn(
        "flex h-full cursor-pointer items-center justify-center rounded-[9px] px-2.5 text-[11.5px] font-medium whitespace-nowrap text-secondary transition-colors duration-150 hover:text-foreground focus-visible:outline-2 focus-visible:outline-accent data-[state=on]:bg-accent data-[state=on]:text-accent-fg data-[state=on]:shadow-[0_1px_4px_rgba(15,23,42,0.14)]",
        className,
      )}
    >
      {children}
    </ToggleGroupPrimitive.Item>
  );
}

/* -------------------------------------------------------------------------- */
/* Dialog (Radix)                                                             */
/* -------------------------------------------------------------------------- */

export function YgDialog({
  open,
  onOpenChange,
  title,
  description,
  contentClassName,
  children,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  description?: string;
  contentClassName?: string;
  children: ReactNode;
}) {
  return (
    <DialogPrimitive.Root open={open} onOpenChange={onOpenChange}>
      <DialogPrimitive.Portal>
        <DialogPrimitive.Overlay className="yg-radix-fade fixed inset-0 z-50 bg-black/28 backdrop-blur-[3px]" />
        <DialogPrimitive.Content
          style={{ overscrollBehavior: "contain" }}
          className={cn(
            "yg-radix-pop bento-card fixed top-1/2 left-1/2 z-50 w-[calc(100vw-32px)] max-w-[380px] -translate-x-1/2 -translate-y-1/2 rounded-[22px] border border-line p-5 focus:outline-none",
            contentClassName,
          )}
        >
          <div className="mb-3.5 flex items-start justify-between gap-2">
            <div>
              <DialogPrimitive.Title className="text-[15px] font-semibold tracking-tight text-foreground">
                {title}
              </DialogPrimitive.Title>
              {description && (
                <DialogPrimitive.Description className="mt-0.5 text-[12px] text-secondary">
                  {description}
                </DialogPrimitive.Description>
              )}
            </div>
            <DialogPrimitive.Close
              aria-label="关闭"
              className="flex size-7 shrink-0 cursor-pointer items-center justify-center rounded-full text-muted transition-colors hover:bg-subtle hover:text-foreground"
            >
              <X className="size-4" />
            </DialogPrimitive.Close>
          </div>
          {children}
        </DialogPrimitive.Content>
      </DialogPrimitive.Portal>
    </DialogPrimitive.Root>
  );
}

/* -------------------------------------------------------------------------- */
/* DropdownMenu & Popover (Radix)                                             */
/* -------------------------------------------------------------------------- */

export const YgDropdownRoot = DropdownMenuPrimitive.Root;
export const YgDropdownTrigger = DropdownMenuPrimitive.Trigger;
export const YgDropdownPortal = DropdownMenuPrimitive.Portal;
export const YgDropdownLabel = DropdownMenuPrimitive.Label;
export const YgDropdownSeparator = DropdownMenuPrimitive.Separator;

export function YgDropdownContent({
  className,
  align = "end",
  sideOffset = 8,
  children,
}: {
  className?: string;
  align?: "start" | "center" | "end";
  sideOffset?: number;
  children: ReactNode;
}) {
  return (
    <DropdownMenuPrimitive.Portal>
      <DropdownMenuPrimitive.Content
        align={align}
        sideOffset={sideOffset}
        style={{ overscrollBehavior: "contain" }}
        className={cn(
          "yg-radix-pop bento-card z-50 min-w-[232px] rounded-[18px] border border-line p-1.5",
          className,
        )}
      >
        {children}
      </DropdownMenuPrimitive.Content>
    </DropdownMenuPrimitive.Portal>
  );
}

export function YgDropdownItem({
  onSelect,
  active,
  className,
  children,
}: {
  onSelect: () => void;
  active?: boolean;
  className?: string;
  children: ReactNode;
}) {
  return (
    <DropdownMenuPrimitive.Item
      onSelect={onSelect}
      className={cn(
        "flex w-full cursor-pointer items-start gap-2.5 rounded-[12px] px-2.5 py-2 text-start outline-none select-none transition-colors duration-120",
        active
          ? "bg-accent text-accent-fg"
          : "text-foreground data-[highlighted]:bg-subtle",
        className,
      )}
    >
      {children}
    </DropdownMenuPrimitive.Item>
  );
}

export const YgPopoverRoot = PopoverPrimitive.Root;
export const YgPopoverTrigger = PopoverPrimitive.Trigger;

export function YgPopoverContent({
  className,
  align = "end",
  sideOffset = 8,
  children,
}: {
  className?: string;
  align?: "start" | "center" | "end";
  sideOffset?: number;
  children: ReactNode;
}) {
  return (
    <PopoverPrimitive.Portal>
      <PopoverPrimitive.Content
        align={align}
        sideOffset={sideOffset}
        style={{ overscrollBehavior: "contain" }}
        className={cn(
          "yg-radix-pop bento-card z-50 rounded-[20px] border border-line p-3 focus:outline-none",
          className,
        )}
      >
        {children}
      </PopoverPrimitive.Content>
    </PopoverPrimitive.Portal>
  );
}
