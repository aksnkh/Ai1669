import { Component, signal } from "@angular/core";
import { FormsModule } from "@angular/forms";
import { api, request, message } from "./api";

interface Profile {
  voice: string;
  speed: number;
  randomPerCall: boolean;
}
interface Settings {
  current: Profile;
  ready: boolean;
  persistent: boolean;
}

@Component({
  imports: [FormsModule],
  templateUrl: "speakers.html",
  styles: [
    `
      label {
        display: flex;
        align-items: center;
        gap: 12px;
      }
      input[type="radio"],
      input[type="range"] {
        accent-color: var(--accent);
        width: auto;
        margin: 0;
        padding: 0;
      }
      input[type="range"] {
        flex: 1;
        min-width: 80px;
        max-width: 320px;
      }
      .row label {
        flex: 1;
      }
    `,
  ],
})
export class Speakers {
  voices = ["nova", "shimmer", "onyx"];
  data = signal<Settings | null>(null);
  draft: Profile = { voice: "nova", speed: 1.18, randomPerCall: false };
  busy = signal("");
  error = signal("");
  notice = signal("");
  clip = signal("");
  previewName = "";
  disposed = false;
  constructor() {
    void this.load();
  }
  async run(label: string, action: () => Promise<void>) {
    this.busy.set(label);
    this.error.set("");
    this.notice.set("");
    try {
      await action();
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set("");
    }
  }
  load() {
    return this.run("دریافت تنظیمات…", async () => {
      const state: Settings = await (await request(api + "speakers")).json();
      this.draft = { ...state.current };
      this.data.set(state);
    });
  }
  clear() {
    URL.revokeObjectURL(this.clip());
    this.clip.set("");
    this.notice.set("");
    this.error.set("");
  }
  preview(voice: string) {
    this.clear();
    return this.run("تولید نمونه…", async () => {
      const response = await request(api + "speakers/preview", "POST", {
        ...this.draft,
        voice,
        randomPerCall: false,
      });
      const blob = await response.blob();
      if (!this.disposed) {
        this.previewName = voice;
        this.clip.set(URL.createObjectURL(blob));
      }
    });
  }
  save() {
    return this.run("آماده‌سازی پیام‌ها و ذخیره تنظیمات…", async () => {
      const current = await (
        await request(api + "speakers", "PUT", this.draft)
      ).json();
      this.data.set({ ...this.data()!, current });
      this.notice.set("تنظیمات برای تماس‌های بعدی ۶۲۰ ذخیره شد.");
    });
  }
  ngOnDestroy() {
    this.disposed = true;
    this.clear();
  }
}
