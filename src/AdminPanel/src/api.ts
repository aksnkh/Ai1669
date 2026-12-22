import { Injectable, signal } from "@angular/core";
export const api = "/dashboard/api/";
export async function request(url: string, method = "GET", data?: object) {
  const form = data instanceof FormData;
  const res = await fetch(url, {
    method,
    cache: "no-store",
    headers: {
      "X-Dashboard": "1",
      ...(data && !form ? { "Content-Type": "application/json" } : {}),
    },
    body: form ? data : JSON.stringify(data),
    signal: AbortSignal.timeout(method === "GET" ? 10000 : 180000),
  });
  if (!res.ok) {
    const e = await res.json().catch(() => ({}));
    throw Error(e.detail || e.title || "درخواست انجام نشد.");
  }
  return res;
}
export function message(e: unknown) {
  return e instanceof Error && /[آ-ی]/.test(e.message)
    ? e.message
    : "درخواست انجام نشد. اتصال به سرویس را بررسی کنید.";
}
export interface Entry {
  id: string;
  source: string;
  started: string;
  stage: string;
  transcript: string | null;
  city: string | null;
  callId?: string;
  replyAudioId?: string | null;
  voice?: string;
  deviceTurn: boolean;
  device: string | null;
  status: string | null;
  reply: string | null;
  intro: string | null;
  correction: string | null;
  stt: number | null;
  recognition: number | null;
  tts: number | null;
  total: number | null;
  firstAudio: number | null;
  timing?: {
    reused: boolean;
    connectMs: number | null;
    setupMs: number | null;
    waitMs: number | null;
    speechMs: number | null;
    stopAtMs: number | null;
    finalMs: number | null;
    pcmMs: number | null;
    bufferMs: number | null;
    gaps: number | null;
    gapTotalMs: number | null;
  } | null;
  maxGapMs: number | null;
}
export const fa = (n: number) => n.toLocaleString("fa-IR");
export const time = (s: string) => new Date(s).toLocaleTimeString("fa-IR");
@Injectable({ providedIn: "root" })
export class Live {
  rows = signal<Entry[]>([]);
  sample = signal("");
  streamSample = signal("");
  online = signal<boolean | null>(null);
  clock = signal("");
  selected = signal("");
  phrase = "";
  constructor() {
    void this.poll();
  }
  private async poll() {
    try {
      const r = await request(api + "live");
      this.rows.set(await r.json());
      this.streamSample.set(r.headers.get("X-620-Recording") || "");
      this.sample.set(r.headers.get("X-Test-Recording") || "");
      this.online.set(true);
    } catch {
      this.online.set(false);
    }
    this.clock.set(
      new Date().toLocaleString("fa-IR", {
        dateStyle: "long",
        timeStyle: "medium",
      }),
    );
    setTimeout(() => this.poll(), document.hidden ? 5000 : 1000);
  }
}
