import { Component, signal } from "@angular/core";
import { FormsModule } from "@angular/forms";
import { RouterLink } from "@angular/router";
import { api, request, message, fa } from "./api";

interface City {
  cityId: number;
  cityName: string;
  isActive: boolean;
  deviceIds: number[];
}
interface Device {
  id: number;
  name: string;
  active: boolean;
}
interface Coverage {
  persistent: boolean;
  items: City[];
  devices: Device[];
}
@Component({
  imports: [FormsModule, RouterLink],
  templateUrl: "cities.html",
  styles: [
    `
      .grid {
        display: grid;
        grid-template-columns: repeat(auto-fit, minmax(min(190px, 100%), 1fr));
        gap: 10px;
      }
      .grid label {
        padding: 10px;
        border: 1px solid var(--line);
        border-radius: 10px;
        cursor: pointer;
      }
      .grid .chosen {
        background: #e8f8f4;
        border-color: #76c2b5;
      }
      .summary {
        flex: 1;
        min-width: min(210px, 100%);
      }
      .summary small {
        display: block;
      }
      h3 {
        margin: 0;
        font-size: 16px;
      }
      .line input[type="search"] {
        max-width: 290px;
        margin: 0;
      }
    `,
  ],
})
export class Cities {
  fa = fa;
  data = signal<Coverage | null>(null);
  busy = signal(false);
  error = signal("");
  note = signal("");
  draft = signal<City | null>(null);
  filter = "";
  search = "";
  constructor() {
    void this.load();
  }
  matches(name: string, query: string) {
    const key = (s: string) =>
      s
        .replace(/ي/g, "ی")
        .replace(/ك/g, "ک")
        .replace(/[\s‌]/g, "")
        .toLowerCase();
    return key(name).includes(key(query));
  }
  async load() {
    this.busy.set(true);
    this.error.set("");
    try {
      this.data.set(await (await request(api + "city-coverage")).json());
    } catch {
      this.data.set(null);
      this.error.set(
        "دریافت اطلاعات ممکن نشد. اتصال API و اجرای اسکریپت 03-city-coverage.sql را بررسی کنید.",
      );
    } finally {
      this.busy.set(false);
    }
  }
  edit(city?: City) {
    this.note.set("");
    this.error.set("");
    this.search = "";
    this.draft.set(
      city
        ? { ...city, deviceIds: [...city.deviceIds] }
        : { cityId: 0, cityName: "", isActive: true, deviceIds: [] },
    );
    window.scrollTo(0, 0);
  }
  toggle(city: City, id: number, checked: boolean) {
    city.deviceIds = checked
      ? [...city.deviceIds, id]
      : city.deviceIds.filter((x) => x !== id);
  }
  covered(city: City, devices: Device[]) {
    if (!city.isActive) return "پوشش این شهر غیرفعال است";
    return (
      devices
        .filter((d) => d.active && city.deviceIds.includes(d.id))
        .map((d) => d.name)
        .join("، ") || "بدون دستگاه فعال"
    );
  }
  async save(city: City, remove = false) {
    if (this.busy()) return;
    if (
      remove &&
      !confirm(
        "شهر «" +
          city.cityName +
          "» و پوشش دستگاه‌های آن حذف شود؟ خود دستگاه‌ها باقی می‌مانند.",
      )
    )
      return;
    this.busy.set(true);
    this.error.set("");
    this.note.set("");
    try {
      const { cityId, ...body } = city;
      await request(
        api + "cities" + (cityId ? "/" + cityId : ""),
        remove ? "DELETE" : cityId ? "PUT" : "POST",
        remove ? undefined : body,
      );
      this.note.set(remove ? "شهر حذف شد." : "شهر و پوشش دستگاه‌ها ذخیره شد.");
      this.filter = "";
      this.draft.set(null);
      await this.load();
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
      window.scrollTo(0, 0);
    }
  }
}
