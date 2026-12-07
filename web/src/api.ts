export interface CategorisedTransaction {
  date: string;
  narration: string;
  amount: number;
  type: 'debit' | 'credit';
  category: string;
  confidence: number;
}

export interface CategoryTotal { category: string; total: number; count: number }
export interface Anomaly { date: string; narration: string; amount: number; category: string; typicalAmount: number; pValue: number }
export interface DailyPoint { date: string; amount: number }
export interface ForecastDay { date: string; expected: number; lower: number; upper: number }
export interface Forecast { historyDays: number; horizonDays: number; total: number; lower: number; upper: number; days: ForecastDay[] }

export interface Analysis {
  modelVersion: string;
  summary: { from: string; to: string; count: number; totalSpend: number; totalIncome: number; byCategory: CategoryTotal[] };
  transactions: CategorisedTransaction[];
  anomalies: Anomaly[];
  daily: DailyPoint[];
  forecast: Forecast | null;
  forecastNote: string | null;
}

interface Scores { accuracy: number; macroF1: number; rows: number }
interface Split { model: Scores; keywordRules: Scores; atThreshold: { threshold: number; coverage: number; accuracyWhenAnswered: number } }
export interface ModelInfo { modelVersion: string; trainer: string; trainedAtUtc: string; trainRows: number; dataSource: string; seenMerchants: Split; unseenMerchants: Split }

export const MAX_UPLOAD_BYTES = 1_000_000;

/** Turns any failed response into one sentence a visitor can act on. */
async function failure(response: Response): Promise<Error> {
  if (response.status === 429) return new Error('Too many requests from this network. Please try again in a minute.');
  try {
    const problem = await response.json();
    return new Error(problem.detail ?? problem.title ?? `The server answered ${response.status}.`);
  } catch {
    return new Error(`The server answered ${response.status}.`);
  }
}

export async function getModelInfo(): Promise<ModelInfo> {
  const response = await fetch('/api/model-info');
  if (!response.ok) throw await failure(response);
  return response.json();
}

export async function getSampleCsv(): Promise<string> {
  const response = await fetch('/api/sample');
  if (!response.ok) throw await failure(response);
  return response.text();
}

export async function analyse(csv: string): Promise<Analysis> {
  const response = await fetch('/api/analyse', { method: 'POST', headers: { 'Content-Type': 'text/csv' }, body: csv });
  if (!response.ok) throw await failure(response);
  return response.json();
}
