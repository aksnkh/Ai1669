import { Component, inject, signal } from "@angular/core";
import { bootstrapApplication } from "@angular/platform-browser";
import {
  provideRouter,
  RouterOutlet,
  RouterLink,
  RouterLinkActive,
  withHashLocation,
  withInMemoryScrolling,
} from "@angular/router";
import {
  LucideAngularModule,
  AudioLines,
  Activity,
  History,
  MapPin,
  Wrench,
  Languages,
  Mic,
  Headphones,
  Volume2,
  Menu,
} from "lucide-angular";
import { Speakers } from "./speakers";
import { Live } from "./api";
import { Monitor } from "./monitor";
import { Cities } from "./cities";
import { Catalog } from "./catalog";
import { Studio } from "./studio";
const groups = [
  {
    name: "مرکز تماس",
    links: [
      { path: "live", title: "پایش زنده", icon: Activity, component: Monitor },
      {
        path: "history",
        title: "تاریخچه درخواست‌ها",
        icon: History,
        component: Monitor,
      },
    ],
  },
  {
    name: "مدیریت خدمات",
    links: [
      {
        path: "cities",
        title: "شهرهای تحت پوشش",
        icon: MapPin,
        component: Cities,
      },
      { path: "devices", title: "دستگاه‌ها", icon: Wrench, component: Catalog },
    ],
  },
  {
    name: "اپراتور هوشمند",
    links: [
      {
        path: "corrections",
        title: "اصلاح شنیدار شهر",
        icon: Languages,
        component: Catalog,
      },
      {
        path: "device-corrections",
        title: "اصلاح شنیدار دستگاه",
        icon: Languages,
        component: Catalog,
      },
      {
        path: "speakers",
        title: "مدیریت گوینده",
        icon: AudioLines,
        component: Speakers,
      },
      {
        path: "intros",
        title: "ابتدای پاسخ",
        icon: Volume2,
        component: Studio,
      },
    ],
  },
  {
    name: "ابزارهای آزمایش",
    links: [
      { path: "test", title: "آزمایش اپراتور", icon: Mic, component: Studio },
      {
        path: "sample",
        title: "صدای ورودی تلفن",
        icon: Headphones,
        component: Studio,
      },
    ],
  },
];
@Component({
  selector: "app-root",
  imports: [RouterOutlet, RouterLink, RouterLinkActive, LucideAngularModule],
  template: ` @if (open()) {
      <button
        class="shade"
        aria-label="بستن منو"
        (click)="open.set(false)"
      ></button>
    }
    <aside [class.open]="open()">
      <strong
        ><i><lucide-icon [img]="logo" /></i> آچار سرویس</strong
      >
      <nav>
        @for (g of groups; track g.name) {
          <small>{{ g.name }}</small>
          @for (l of g.links; track l.path) {
            <a
              [routerLink]="l.path"
              routerLinkActive="current"
              ariaCurrentWhenActive="page"
              (click)="open.set(false); live.selected.set('')"
              ><lucide-icon [img]="l.icon" [size]="19" />{{ l.title }}</a
            >
          }
        }
      </nav>
    </aside>
    <div class="shell">
      <header>
        <button class="menu" aria-label="منو" (click)="open.set(true)">
          <lucide-icon [img]="menu" /></button
        ><b>مدیریت مرکز تماس</b><time>{{ live.clock() }}</time>
        <span class="pill" [class.bad]="live.online() === false">{{
          live.online() === null
            ? "در حال اتصال"
            : live.online()
              ? "● API متصل"
              : "قطع ارتباط"
        }}</span>
      </header>
      <main><router-outlet /></main>
      <footer>
        آچار سرویس · مرکز تماس ۱۶۶۹
      </footer>
    </div>`,
})
class App {
  groups = groups;
  live = inject(Live);
  logo = AudioLines;
  menu = Menu;
  open = signal(false);
}
bootstrapApplication(App, {
  providers: [
    provideRouter(
      [
        ...groups.flatMap((g) =>
          g.links.map(({ path, title, component }) => ({
            path,
            title: title + " | آچار سرویس",
            component,
            data: { title },
          })),
        ),
        { path: "**", redirectTo: "live" },
      ],
      withHashLocation(),
      withInMemoryScrolling({ scrollPositionRestoration: "top" }),
    ),
  ],
});
