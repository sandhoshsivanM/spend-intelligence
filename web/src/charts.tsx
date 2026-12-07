import { useEffect, useMemo, useRef, useState } from 'react';
import type { CategoryTotal, DailyPoint, Forecast } from './api';
import { compactInr, dayMonth, inr } from './format';

interface Week { start: string; end: string; total: number; lower?: number; upper?: number; forecast: boolean }

/**
 * Daily spend is too spiky to read (rent day dwarfs everything), so the chart shows
 * 7-day totals. Buckets are anchored on the last real day, so every bucket is a full
 * week and actual and forecast weeks never share a bucket.
 */
export function toWeeks(daily: DailyPoint[], forecast: Forecast | null): Week[] {
  const weeks: Week[] = [];
  for (let end = daily.length; end - 7 >= 0; end -= 7) {
    const days = daily.slice(end - 7, end);
    weeks.unshift({ start: days[0]!.date, end: days[6]!.date, total: sum(days.map(d => d.amount)), forecast: false });
  }
  const future = forecast?.days ?? [];
  for (let start = 0; start + 7 <= future.length; start += 7) {
    const days = future.slice(start, start + 7);
    weeks.push({
      start: days[0]!.date, end: days[6]!.date, forecast: true,
      total: sum(days.map(d => d.expected)), lower: sum(days.map(d => d.lower)), upper: sum(days.map(d => d.upper)),
    });
  }
  return weeks;
}

const sum = (values: number[]) => values.reduce((a, b) => a + b, 0);

function niceMax(value: number): { max: number; step: number } {
  if (value <= 0) return { max: 1, step: 1 };
  const rough = value / 4;
  const magnitude = 10 ** Math.floor(Math.log10(rough));
  const step = [1, 2, 2.5, 5, 10].map(m => m * magnitude).find(s => s >= rough)!;
  return { max: Math.ceil(value / step) * step, step };
}

function useWidth<T extends HTMLElement>(): [React.RefObject<T | null>, number] {
  const ref = useRef<T>(null);
  const [width, setWidth] = useState(720);
  useEffect(() => {
    if (!ref.current) return;
    const observer = new ResizeObserver(entries => setWidth(Math.max(280, entries[0]!.contentRect.width)));
    observer.observe(ref.current);
    return () => observer.disconnect();
  }, []);
  return [ref, width];
}

export function WeeklyChart({ daily, forecast }: { daily: DailyPoint[]; forecast: Forecast | null }) {
  const weeks = useMemo(() => toWeeks(daily, forecast), [daily, forecast]);
  const [ref, width] = useWidth<HTMLDivElement>();
  const [hover, setHover] = useState<number | null>(null);

  if (weeks.length < 2) return <p className="muted">Not enough history to draw a weekly chart.</p>;

  const height = 260;
  const pad = { top: 12, right: 16, bottom: 28, left: 48 };
  const plotW = width - pad.left - pad.right;
  const plotH = height - pad.top - pad.bottom;
  const { max, step } = niceMax(Math.max(...weeks.map(w => w.upper ?? w.total)));
  const x = (i: number) => pad.left + (i / (weeks.length - 1)) * plotW;
  const y = (v: number) => pad.top + plotH - (v / max) * plotH;

  const lastActual = weeks.findLastIndex(w => !w.forecast);
  const path = (indices: number[], value: (w: Week) => number) =>
    indices.map((i, n) => `${n === 0 ? 'M' : 'L'}${x(i).toFixed(1)},${y(value(weeks[i]!)).toFixed(1)}`).join(' ');
  const actualIdx = weeks.map((_, i) => i).filter(i => i <= lastActual);
  const futureIdx = weeks.map((_, i) => i).filter(i => i > lastActual);
  // The forecast line and band start at the last real point so the two read as one continuous story.
  const joined = lastActual >= 0 && futureIdx.length > 0 ? [lastActual, ...futureIdx] : [];
  const band = joined.length
    ? `${path(joined, w => w.upper ?? w.total)} ${[...joined].reverse().map(i => `L${x(i).toFixed(1)},${y(weeks[i]!.lower ?? weeks[i]!.total).toFixed(1)}`).join(' ')} Z`
    : '';

  const ticks = Array.from({ length: Math.round(max / step) + 1 }, (_, i) => i * step);
  const labelEvery = Math.ceil(weeks.length / Math.max(2, Math.floor(plotW / 70)));

  const onMove = (event: React.PointerEvent<SVGSVGElement>) => {
    const box = event.currentTarget.getBoundingClientRect();
    const ratio = (event.clientX - box.left - pad.left) / plotW;
    setHover(Math.min(weeks.length - 1, Math.max(0, Math.round(ratio * (weeks.length - 1)))));
  };

  const hovered = hover === null ? null : weeks[hover]!;
  const tipLeft = hover === null ? 0 : Math.min(Math.max(x(hover), 90), width - 90);

  return (
    <div className="viz-root">
      <div className="legend" aria-hidden="true">
        <span><svg width="22" height="8"><line x1="0" y1="4" x2="22" y2="4" className="line-actual" /></svg>Actual</span>
        {joined.length > 0 && <>
          <span><svg width="22" height="8"><line x1="0" y1="4" x2="22" y2="4" className="line-forecast" /></svg>Forecast</span>
          <span><svg width="14" height="10"><rect width="14" height="10" rx="2" className="band" /></svg>95% range</span>
        </>}
      </div>
      <div className="chart" ref={ref}>
        <svg width={width} height={height} role="img"
          aria-label={`Spend per week from ${dayMonth(weeks[0]!.start)} to ${dayMonth(weeks.at(-1)!.end)}${joined.length ? ', including the forecast' : ''}. The same numbers are in the table below.`}
          onPointerMove={onMove} onPointerLeave={() => setHover(null)}>
          {ticks.map(t => (
            <g key={t}>
              <line x1={pad.left} x2={width - pad.right} y1={y(t)} y2={y(t)} className="grid" />
              <text x={pad.left - 8} y={y(t)} dy="0.32em" textAnchor="end" className="tick">{compactInr(t)}</text>
            </g>
          ))}
          {weeks.map((w, i) => i % labelEvery === 0 && (
            <text key={w.start} x={x(i)} y={height - 8} textAnchor={i === weeks.length - 1 ? 'end' : 'middle'} className="tick">{dayMonth(w.start)}</text>
          ))}
          {band && <path d={band} className="band" />}
          <path d={path(actualIdx, w => w.total)} className="line-actual" fill="none" />
          {joined.length > 0 && <path d={path(joined, w => w.total)} className="line-forecast" fill="none" />}
          {hovered && hover !== null && <>
            <line x1={x(hover)} x2={x(hover)} y1={pad.top} y2={pad.top + plotH} className="crosshair" />
            <circle cx={x(hover)} cy={y(hovered.total)} r="5" className="marker" />
          </>}
        </svg>
        {hovered && (
          <div className="tooltip" style={{ left: tipLeft }} role="status">
            <div className="tooltip-title">{dayMonth(hovered.start)} to {dayMonth(hovered.end)}</div>
            <div><strong>{inr(hovered.total)}</strong> {hovered.forecast ? 'forecast' : 'spent'}</div>
            {hovered.forecast && <div className="muted">range {inr(hovered.lower!)} to {inr(hovered.upper!)}</div>}
          </div>
        )}
      </div>
      <details className="table-view">
        <summary>View as table</summary>
        <table>
          <thead><tr><th>Week</th><th className="num">Spend</th><th>Kind</th><th className="num">Range</th></tr></thead>
          <tbody>
            {weeks.map(w => (
              <tr key={w.start}>
                <td>{dayMonth(w.start)} to {dayMonth(w.end)}</td>
                <td className="num">{inr(w.total)}</td>
                <td>{w.forecast ? 'Forecast' : 'Actual'}</td>
                <td className="num">{w.forecast ? `${inr(w.lower!)} to ${inr(w.upper!)}` : ''}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </details>
    </div>
  );
}

/** Ranked horizontal bars: one measure, one hue, the value printed beside every bar. */
export function CategoryBars({ totals }: { totals: CategoryTotal[] }) {
  const max = Math.max(...totals.map(t => t.total), 1);
  const all = sum(totals.map(t => t.total)) || 1;
  return (
    <ul className="bars viz-root">
      {totals.map(t => (
        <li key={t.category} title={`${t.count} transactions, ${Math.round((t.total / all) * 100)}% of spend`}>
          <span className="bar-label">{t.category}</span>
          <span className="bar-track">
            <span className={t.category === 'Uncategorised' ? 'bar bar-neutral' : 'bar'} style={{ width: `${Math.max(0.5, (t.total / max) * 100)}%` }} />
          </span>
          <span className="bar-value">{inr(t.total)}</span>
          <span className="bar-share muted">{Math.round((t.total / all) * 100)}%</span>
        </li>
      ))}
    </ul>
  );
}
