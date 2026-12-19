import { Component, computed, inject } from "@angular/core";
import { ActivatedRoute, Router } from "@angular/router";
import { Live, Entry, time, fa } from "./api";
@Component({ templateUrl: "monitor.html" })
export class Monitor {
  live = inject(Live);
  router = inject(Router);
  history = inject(ActivatedRoute).snapshot.routeConfig?.path === "history";
  item = computed(
    () =>
      this.live.rows().find((x) => x.id === this.live.selected()) ??
      this.live.rows()[0],
  );
  time = time;
  fa = fa;
  elapsed = (n: number | null) => (n == null ? "—" : fa(n / 1000) + " ثانیه");
  labels: Record<string, string> = {
    Active: "تحت پوشش",
    Inactive: "خارج از پوشش",
    NoSpeech: "بدون گفتار",
    MultipleCities: "چند شهر",
    ConfirmDevice: "نیاز به تأیید دستگاه",
    AwaitingDevice: "در انتظار نام دستگاه",
    UnknownDevice: "دستگاه نامشخص",
    MultipleDevices: "چند دستگاه",
    CoverageUnavailable: "بررسی پوشش ممکن نشد",
    UnknownCity: "شهر نامشخص",
  };
  view(e: Entry) {
    this.live.selected.set(e.id);
    this.router.navigate(["/live"]);
    window.scrollTo(0, 0);
  }
  fix(e: Entry) {
    this.live.phrase = e.transcript || "";
    this.router.navigate([e.deviceTurn ? "/device-corrections" : "/corrections"]);
  }
}
