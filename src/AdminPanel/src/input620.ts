import { Component, inject, signal } from "@angular/core";
import { FormsModule } from "@angular/forms";
import { Live, api, request, message, time } from "./api";

interface Profile {
  enabled: boolean;
  gainDb: number;
  threshold: number;
}

@Component({
  selector: "app-input620",
  imports: [FormsModule],
  templateUrl: "input620.html",
  styles: [
    `
      .controls {
        display: grid;
        grid-template-columns: repeat(auto-fit, minmax(min(240px, 100%), 1fr));
        gap: 20px;
      }
      .controls label {
        display: block;
      }
      input[type="range"] {
        accent-color: var(--accent);
        padding: 0;
      }
      audio {
        width: 100%;
      }
      section {
        margin-top: 0;
      }
    `,
  ],
})
export class Input620 {
  live = inject(Live);
  api = api;
  time = time;
  profile = signal<Profile | null>(null);
  busy = signal(false);
  note = signal("");
  error = signal("");
  stage = "device";
  constructor() {
    void this.load();
  }
  async run(fn: () => Promise<void>) {
    this.busy.set(true);
    this.error.set("");
    this.note.set("");
    try {
      await fn();
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
    }
  }
  load() {
    return this.run(async () =>
      this.profile.set(await (await request(api + "input620")).json()),
    );
  }
  save(p: Profile) {
    return this.run(async () => {
      this.profile.set(
        await (await request(api + "input620", "PUT", p)).json(),
      );
      this.note.set("تنظیمات برای تماس بعدی ۶۲۰ ذخیره شد.");
    });
  }
  capture(state: string) {
    return this.run(async () => {
      await request(
        api + "sample620" + (state === "off" ? "/" + this.stage : ""),
        state === "off" ? "POST" : "DELETE",
      );
      this.live.streamSample.set("");
    });
  }
  row(id: string) {
    return this.live.rows().find((r) => r.id === id);
  }
  pauseOthers(el: HTMLAudioElement) {
    document.querySelectorAll("audio").forEach((a) => {
      if (a !== el) a.pause();
    });
  }
}
