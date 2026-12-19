import { Component, inject, signal } from "@angular/core";
import { Input620 } from "./input620";
import { FormsModule } from "@angular/forms";
import { ActivatedRoute } from "@angular/router";
import { Live, api, request, message, time } from "./api";
interface Intros {
  enabled: boolean;
  items: { text: string; index: number; ready: boolean }[];
}
@Component({ imports: [FormsModule, Input620], templateUrl: "studio.html" })
export class Studio {
  route = inject(ActivatedRoute).snapshot;
  path = this.route.routeConfig?.path;
  title = this.route.data["title"];
  live = inject(Live);
  api = api;
  busy = signal(false);
  note = signal("");
  intros = signal<Intros | null>(null);
  text = "";
  audio = signal("");
  recording = signal(false);
  rec?: MediaRecorder;
  disposed = false;
  constructor() {
    if (this.path === "intros") void this.intro();
  }
  async run(fn: () => Promise<void>) {
    this.busy.set(true);
    this.note.set("");
    try {
      await fn();
    } catch (e) {
      this.note.set(message(e));
    } finally {
      this.busy.set(false);
    }
  }
  intro(enabled?: boolean) {
    return this.run(async () => {
      const r = await request(
        api + "intros",
        enabled === undefined ? "GET" : "PUT",
        enabled === undefined ? undefined : { enabled },
      );
      this.intros.set(await r.json());
    });
  }
  play(player: HTMLAudioElement) {
    document.querySelectorAll("audio").forEach((a) => {
      if (a !== player) a.pause();
    });
  }
  sampleTime() {
    const e = this.live.rows().find((x) => x.id === this.live.sample());
    return e ? time(e.started) : "";
  }
  capture() {
    return this.run(async () => {
      await request(
        api + "sample",
        this.live.sample() === "off" ? "POST" : "DELETE",
      );
      this.live.sample.set("");
    });
  }
  test(form?: FormData) {
    return this.run(async () => {
      this.live.selected.set("");
      URL.revokeObjectURL(this.audio());
      this.audio.set("");
      const r = await request(
        "/api/voice-coverage" + (form ? "" : "/text"),
        "POST",
        form || { transcript: this.text },
      );
      const blob = await r.blob();
      if (!this.disposed) this.audio.set(URL.createObjectURL(blob));
    });
  }
  async mic() {
    if (this.recording()) {
      this.rec?.stop();
      return;
    }
    this.note.set("");
    this.busy.set(true);
    let stream: MediaStream | undefined;
    try {
      const type = ["audio/webm", "audio/ogg", "audio/mp4"].find((t) =>
        MediaRecorder.isTypeSupported(t),
      );
      if (!type) throw Error();
      stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      if (this.disposed) {
        stream.getTracks().forEach((t) => t.stop());
        return;
      }
      const rec = (this.rec = new MediaRecorder(stream, { mimeType: type }));
      const chunks: Blob[] = [];
      rec.ondataavailable = (e) => chunks.push(e.data);
      rec.onstop = () => {
        clearTimeout(timer);
        stream?.getTracks().forEach((t) => t.stop());
        this.recording.set(false);
        if (this.disposed) return;
        const body = new FormData();
        body.append(
          "audio",
          new Blob(chunks, { type }),
          "test." + type.split("/")[1],
        );
        void this.test(body);
      };
      rec.start();
      this.recording.set(true);
      const timer = setTimeout(() => {
        if (rec.state === "recording") rec.stop();
      }, 20000);
    } catch {
      stream?.getTracks().forEach((t) => t.stop());
      this.note.set("دسترسی میکروفون و پشتیبانی مرورگر را بررسی کنید.");
    } finally {
      this.busy.set(false);
    }
  }
  ngOnDestroy() {
    this.disposed = true;
    if (this.rec?.state === "recording") this.rec.stop();
    URL.revokeObjectURL(this.audio());
  }
}
