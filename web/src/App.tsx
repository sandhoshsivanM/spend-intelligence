import { useEffect, useMemo, useRef, useState } from 'react';
import { analyse, getModelInfo, getSampleCsv, MAX_UPLOAD_BYTES, type Analysis, type ModelInfo } from './api';
import { CategoryBars, WeeklyChart } from './charts';
import { fullDate, inr, percent } from './format';

type Status = { kind: 'idle' } | { kind: 'loading'; slow: boolean } | { kind: 'error'; message: string };

const PAGE = 100;

export function App() {
  const [status, setStatus] = useState<Status>({ kind: 'idle' });
  const [analysis, setAnalysis] = useState<Analysis | null>(null);
  const [source, setSource] = useState('');
  const [model, setModel] = useState<ModelInfo | null>(null);
  const fileInput = useRef<HTMLInputElement>(null);

  // Doubles as the wake-up call for the free host, which sleeps when idle.
  useEffect(() => { getModelInfo().then(setModel).catch(() => setModel(null)); }, []);

  // ?sample in the address opens the page with the sample statement already analysed (a shareable demo link).
  const autoRan = useRef(false);
  useEffect(() => {
    if (autoRan.current || !new URLSearchParams(location.search).has('sample')) return;
    autoRan.current = true;
    void run('Sample statement', getSampleCsv);
  }, []);

  async function run(label: string, loadCsv: () => Promise<string>) {
    setStatus({ kind: 'loading', slow: false });
    const slowTimer = setTimeout(() => setStatus({ kind: 'loading', slow: true }), 4000);
    try {
      const result = await analyse(await loadCsv());
      setAnalysis(result);
      setSource(label);
      setStatus({ kind: 'idle' });
    } catch (error) {
      setStatus({ kind: 'error', message: error instanceof Error ? error.message : 'Something went wrong.' });
    } finally {
      clearTimeout(slowTimer);
    }
  }

  function onFile(file: File | undefined) {
    if (!file) return;
    if (file.size > MAX_UPLOAD_BYTES) {
      setStatus({ kind: 'error', message: `That file is ${(file.size / 1_000_000).toFixed(1)} MB; the limit is 1 MB.` });
      return;
    }
    void run(file.name, () => file.text());
  }

  const busy = status.kind === 'loading';

  return (
    <main>
      <header>
        <h1>Spend Intelligence</h1>
        <p className="lede">
          Give it a bank statement. It names the category of every transaction, points out spends
          that are unusual for you, and forecasts next month. Built with ML.NET.
        </p>
      </header>

      <section className="card start" aria-label="Choose a statement">
        <div className="actions">
          <button className="primary" disabled={busy} onClick={() => run('Sample statement', getSampleCsv)}>Use sample data</button>
          <button disabled={busy} onClick={() => fileInput.current?.click()}>Upload a CSV</button>
          <input ref={fileInput} type="file" accept=".csv,text/csv,text/plain" hidden
            onChange={e => { onFile(e.target.files?.[0]); e.target.value = ''; }} />
        </div>
        <p className="muted small">
          CSV columns: <code>date, narration, amount, type</code> (type is <code>debit</code> or <code>credit</code>; optional).
          Up to 5,000 rows and 1 MB. Your file is analysed in memory and is never stored or logged.
        </p>
        <div aria-live="polite">
          {status.kind === 'loading' && (
            <p className="status">
              <span className="spinner" aria-hidden="true" /> Analysing…
              {status.slow && ' The free server sleeps when idle; waking it can take up to 30 seconds.'}
            </p>
          )}
          {status.kind === 'error' && <p className="status error" role="alert"><strong>Could not analyse that.</strong> {status.message}</p>}
        </div>
      </section>

      {analysis && <Results analysis={analysis} source={source} />}
      {model && <ModelCard model={model} />}

      <footer className="muted small">
        Demo project. The model is trained on generated narrations, not on real customer data, so treat its output as an illustration.
      </footer>
    </main>
  );
}

function Results({ analysis, source }: { analysis: Analysis; source: string }) {
  const { summary, forecast, forecastNote, anomalies, transactions } = analysis;
  const [category, setCategory] = useState('All');
  const [shown, setShown] = useState(PAGE);
  useEffect(() => { setCategory('All'); setShown(PAGE); }, [analysis]);

  const categories = useMemo(() => ['All', ...[...new Set(transactions.map(t => t.category))].sort()], [transactions]);
  const rows = useMemo(
    () => (category === 'All' ? transactions : transactions.filter(t => t.category === category)).slice().reverse(),
    [transactions, category]);
  const uncategorised = transactions.filter(t => t.category === 'Uncategorised').length;

  return (
    <>
      <p className="muted small period">
        {source}: {summary.count.toLocaleString('en-IN')} transactions, {fullDate(summary.from)} to {fullDate(summary.to)}
      </p>

      <section className="tiles">
        <div className="card tile"><span className="tile-label">Spent</span><span className="tile-value">{inr(summary.totalSpend)}</span></div>
        <div className="card tile"><span className="tile-label">Received</span><span className="tile-value">{inr(summary.totalIncome)}</span></div>
        <div className="card tile">
          <span className="tile-label">Forecast, next {forecast?.horizonDays ?? 30} days</span>
          {forecast
            ? <><span className="tile-value">{inr(forecast.total)}</span><span className="muted small">likely between {inr(forecast.lower)} and {inr(forecast.upper)}</span></>
            : <><span className="tile-value muted">No forecast</span><span className="muted small">{forecastNote}</span></>}
        </div>
      </section>

      <section className="card">
        <h2>Unusual spends</h2>
        {anomalies.length === 0
          ? <p className="muted">Nothing stands out. A category needs at least 12 spends before one can be called unusual.</p>
          : <ul className="anomalies">
              {anomalies.map(a => (
                <li key={`${a.date}-${a.narration}`}>
                  <span className="flag"><span aria-hidden="true">▲</span> Unusual</span>
                  <div>
                    <div><strong>{inr(a.amount)}</strong> on {fullDate(a.date)}, {a.category}</div>
                    <div className="muted small narration">{a.narration}</div>
                    <div className="small">About {Math.round(a.amount / a.typicalAmount)} times your typical {a.category} spend of {inr(a.typicalAmount)}.</div>
                  </div>
                </li>
              ))}
            </ul>}
      </section>

      <section className="card">
        <h2>Spend per week</h2>
        <WeeklyChart daily={analysis.daily} forecast={forecast} />
      </section>

      <section className="card">
        <h2>Where it went</h2>
        <CategoryBars totals={summary.byCategory} />
      </section>

      <section className="card">
        <div className="table-head">
          <h2>Transactions</h2>
          <label className="small">Category{' '}
            <select value={category} onChange={e => { setCategory(e.target.value); setShown(PAGE); }}>
              {categories.map(c => <option key={c}>{c}</option>)}
            </select>
          </label>
        </div>
        {uncategorised > 0 && (
          <p className="muted small">
            {uncategorised} of {transactions.length} were left uncategorised: below 50% confidence the model says so instead of guessing.
          </p>
        )}
        <div className="scroll">
          <table>
            <thead><tr><th>Date</th><th>Narration</th><th>Category</th><th className="num">Confidence</th><th className="num">Amount</th></tr></thead>
            <tbody>
              {rows.slice(0, shown).map((t, i) => (
                <tr key={i}>
                  <td className="nowrap">{fullDate(t.date)}</td>
                  <td className="narration">{t.narration}</td>
                  <td className={t.category === 'Uncategorised' ? 'muted' : undefined}>{t.category}</td>
                  <td className="num">{percent(t.confidence)}</td>
                  <td className="num nowrap">{t.type === 'credit' ? '+' : ''}{inr(t.amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {rows.length > shown && <button onClick={() => setShown(s => s + 500)}>Show more ({rows.length - shown} left)</button>}
      </section>
    </>
  );
}

function ModelCard({ model }: { model: ModelInfo }) {
  const splits = [
    { name: 'Merchants seen in training', split: model.seenMerchants },
    { name: 'Merchants never seen', split: model.unseenMerchants },
  ];
  return (
    <section className="card">
      <h2>How good is the categoriser?</h2>
      <p className="small">
        Measured on held-out rows, next to the keyword rules it replaces. Model {model.modelVersion}, trained on {model.trainRows.toLocaleString('en-IN')} rows.
      </p>
      <div className="scroll">
        <table>
          <thead><tr><th>Test set</th><th className="num">Model accuracy</th><th className="num">Keyword rules</th><th className="num">Answers given</th><th className="num">Right when it answers</th></tr></thead>
          <tbody>
            {splits.map(({ name, split }) => (
              <tr key={name}>
                <td>{name}</td>
                <td className="num">{percent(split.model.accuracy, 1)}</td>
                <td className="num">{percent(split.keywordRules.accuracy, 1)}</td>
                <td className="num">{percent(split.atThreshold.coverage, 1)}</td>
                <td className="num">{percent(split.atThreshold.accuracyWhenAnswered, 1)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="muted small">{model.dataSource}</p>
    </section>
  );
}
