import { Component, inject, signal } from "@angular/core";
import { FormsModule } from "@angular/forms";
import { ActivatedRoute } from "@angular/router";
import { Live, api, request, message } from "./api";
interface City {
  cityName: string;
  cityId: number;
  isActive: boolean;
}
interface Item {
  id?: number;
  name?: string;
  active?: boolean;
  heard?: string;
  cityId?: number;
  deviceId?: number;
  inSentences?: boolean;
}
@Component({ imports: [FormsModule], templateUrl: "catalog.html" })
export class Catalog {
  route = inject(ActivatedRoute).snapshot;
  title = this.route.data["title"];
  path = this.route.routeConfig!.path!;
  deviceRules = this.path === "device-corrections";
  rules = this.deviceRules || this.path === "corrections";
  devices = signal<{ id: number; name: string }[]>([]);
  live = inject(Live);
  cities = signal<City[]>([]);
  items = signal<Item[]>([]);
  busy = signal(false);
  error = signal("");
  storage = signal("");
  notice = signal("");
  draft: Item = {};
  constructor() {
    this.edit();
    void this.load();
  }
  destination(item: Item) {
    if (this.deviceRules)
      return (
        this.devices().find((d) => d.id === item.deviceId)?.name ||
        "دستگاه نامعتبر"
      );
    const id = item.cityId;
    return (
      this.cities().find((c) => c.cityId === id)?.cityName || "شهر نامعتبر"
    );
  }
  edit(item?: Item) {
    this.draft = item
      ? { ...item }
      : this.rules
        ? { heard: "", inSentences: false }
        : { name: "", active: true };
    this.notice.set("");
    this.error.set("");
    window.scrollTo(0, 0);
  }
  async load() {
    this.busy.set(true);
    this.error.set("");
    try {
      if (this.deviceRules)
        this.devices.set((await (await request(api + "devices")).json()).items);
      else if (this.path !== "devices")
        this.cities.set(await (await request(api + "cities")).json());
      const data = await (await request(api + this.path)).json();
      this.storage.set(
        data.persistent
          ? "ذخیره در SQL Server"
          : "حافظه آزمایشی · با توقف برنامه پاک می‌شود",
      );
      this.items.set(data.items);
      if (this.rules && this.live.phrase) {
        const heard = this.live.phrase.trim();
        this.edit(
          this.items().find((r) => r.heard === heard) || {
            heard,
            inSentences: false,
          },
        );
        this.live.phrase = "";
      }
    } catch {
      this.storage.set("");
      this.error.set(
        this.deviceRules
          ? "اتصال و اجرای 04-device-corrections.sql را بررسی کنید."
          : "دریافت اطلاعات ممکن نشد. اتصال و جدول‌های دیتابیس را بررسی کنید.",
      );
    } finally {
      this.busy.set(false);
    }
  }
  async save(remove?: Item) {
    if (this.busy() || !this.storage()) return;
    if (
      remove &&
      !confirm(
        "«" +
          (remove.heard || remove.name) +
          "» حذف شود؟" +
          (this.rules ? "" : " پوشش و اصلاحات شنیداری این دستگاه حذف می‌شوند."),
      )
    )
      return;
    const { id, ...body } = remove || this.draft;
    this.busy.set(true);
    this.notice.set("");
    try {
      await request(
        api + this.path + (id ? "/" + id : ""),
        remove ? "DELETE" : id ? "PUT" : "POST",
        remove ? undefined : body,
      );
      this.edit();
      this.notice.set(remove ? "حذف شد." : "تغییرات ذخیره شد.");
      await this.load();
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
    }
  }
}
