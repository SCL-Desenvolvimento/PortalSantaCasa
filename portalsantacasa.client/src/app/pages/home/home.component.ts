import {
  Component,
  ElementRef,
  NgZone,
  OnDestroy,
  OnInit,
  QueryList,
  ViewChildren
} from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { BirthdayService } from '../../core/services/birthday.service';
import { MenuService } from '../../core/services/menu.service';
import { EventService } from '../../core/services/event.service';
import { UpcomingBirthday } from '../../models/birthday.model';
import { Menu, MENU_PERIOD_LABELS } from '../../models/menu.model';
import { News } from '../../models/news.model';
import { Event } from '../../models/event.model';
import { environment } from '../../../environments/environment';
import { Banner } from '../../models/banner.model';
import { BannerService } from '../../core/services/banner.service';
import { NewsService } from '../../core/services/news.service';
import { Subscription, timer } from 'rxjs';

const menuClock = new Intl.DateTimeFormat('pt-BR', {
  timeZone: 'America/Sao_Paulo',
  weekday: 'long',
  hour: 'numeric',
  hourCycle: 'h23'
});

type DisplayMenu = Menu & { periodLabel: string };

@Component({
  selector: 'app-home',
  standalone: false,
  templateUrl: './home.component.html',
  styleUrls: ['./home.component.css']
})
export class HomeComponent implements OnInit, OnDestroy {

  @ViewChildren('progressBar') private progressBars!: QueryList<ElementRef<HTMLElement>>;

  readonly defaultUserPhotoUrl = `${environment.serverUrl}Uploads/Usuarios/default-user.png`;

  // Estados do componente
  selected: string | null = null;

  // Banner Carousel
  banners: Banner[] = [];
  currentSlide = 0;
  intervalId: any;
  progressInterval?: number;

  // News Carousel
  currentNewsSlide = 0;
  newsAutoSlideInterval: any;

  // Dados
  birthdays: UpcomingBirthday[] = [];
  todayBirthdays: UpcomingBirthday[] = [];
  todayBirthdaysCount: number = 0;
  birthdaysUnavailable = false;
  menuItems: DisplayMenu[] = [];
  todayMenu?: DisplayMenu;
  events: Event[] = [];
  upcomingEvents: Event[] = [];
  latestNews: News[] = [];
  private routeSubscription?: Subscription;
  private menuClockSubscription?: Subscription;
  private destroyed = false;

  constructor(
    private router: Router,
    private route: ActivatedRoute,
    private newsService: NewsService,
    private birthDayService: BirthdayService,
    private menuService: MenuService,
    private eventService: EventService,
    private bannerService: BannerService,
    private ngZone: NgZone
  ) { }

  ngOnInit(): void {
    this.loadAllData();
    const minute = 60_000;
    this.menuClockSubscription = timer(minute - Date.now() % minute, minute)
      .subscribe(() => this.updateTodaysMenu());
    this.loadNews();
    this.startNewsAutoSlide();
    this.routeSubscription = this.route.queryParamMap.subscribe(params => {
      const view = params.get('view');
      this.selected = view && ['events', 'birthdays', 'menu'].includes(view) ? view : null;
      if (this.selected) this.clearIntervals();
      else this.startCarousel();
    });
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.clearIntervals();
    this.clearNewsInterval();
    this.routeSubscription?.unsubscribe();
    this.menuClockSubscription?.unsubscribe();
  }

  // ===== DATA LOADING =====
  loadAllData(): void {
    this.loadBanners();
    this.loadBirthdays();
    this.loadMenu();
    this.loadEvents();
  }

  loadBanners(): void {
    this.bannerService.getBanners().subscribe({
      next: (data) => {
        this.banners = data.map(banner => ({
          ...banner,
          imageUrl: `${environment.serverUrl}${banner.imageUrl}`
        }));
        this.startCarousel();
      },
      error: (err) => {
        console.error('Erro ao buscar banners', err);
      }
    });
  }

  loadBirthdays(): void {
    this.birthDayService.getNextBirthdays().subscribe({
      next: (data) => {
        this.birthdaysUnavailable = false;
        this.birthdays = data;
        const allTodayBirthdays = data.filter(birthday => birthday.isToday);
        this.todayBirthdaysCount = allTodayBirthdays.length;
        this.todayBirthdays = allTodayBirthdays.slice(0, 3);
      },
      error: (err) => {
        this.birthdaysUnavailable = true;
        console.error('Erro ao buscar aniversariantes', err);
      }
    });
  }

  onBirthdayPhotoError(event: ErrorEvent): void {
    const image = event.target as HTMLImageElement;

    if (image.src !== this.defaultUserPhotoUrl) {
      image.src = this.defaultUserPhotoUrl;
    }
  }

  loadMenu(): void {
    this.menuService.getMenu().subscribe({
      next: (data) => {
        this.menuItems = data.map(menu => ({
          ...menu,
          periodLabel: MENU_PERIOD_LABELS[menu.periodo],
          imagemUrl: menu.imagemUrl ? `${environment.serverUrl}${menu.imagemUrl}` : ''
        }));

        this.updateTodaysMenu();
      },
      error: (err) => {
        console.error('Erro ao buscar cardápio', err);
      }
    });
  }

  private updateTodaysMenu(): void {
    // Obter o dia e a hora no fuso do portal.
    const parts = menuClock.formatToParts(new Date());
    const normalizeDay = (day: string) => day.trim().toLowerCase().replace(/-feira$/, '');
    const today = normalizeDay(parts.find(part => part.type === 'weekday')?.value ?? '');
    const hour = Number(parts.find(part => part.type === 'hour')?.value);
    const period = hour >= 18 ? 'Janta' : 'Diurno';

    // Pegar apenas o menu do dia atual para o widget.
    const menusForToday = this.menuItems.filter(menu => normalizeDay(menu.diaDaSemana) === today);
    this.todayMenu = menusForToday.find(menu => menu.periodo === period)
      ?? menusForToday.find(menu => menu.periodo === 'DiaTodo');
  }

  loadEvents(): void {
    this.eventService.getNextEvents().subscribe({
      next: (data) => {
        this.events = data.map(event => ({
          ...event,
          mediaUrl: event.mediaUrl ? `${environment.serverUrl}${event.mediaUrl}` : undefined
        }));

        // Filtrar próximos eventos para o widget
        const now = new Date();
        this.upcomingEvents = this.events
          .filter(event => new Date(event.eventDate) > now)
          .sort((a, b) => new Date(a.eventDate).getTime() - new Date(b.eventDate).getTime())
          .slice(0, 3);
      },
      error: (err) => {
        console.error('Erro ao buscar eventos', err);
      }
    });
  }

  loadNews(): void {
    this.newsService.getNewsPaginated(1, 5, false).subscribe({
      next: (data) => {
        this.latestNews = data.news.map(n => ({
          ...n,
          imageUrl: `${environment.serverUrl}${n.imageUrl}`
        }))
      },
      error: (err) => {

      }
    })
  }

  // ===== BANNER CAROUSEL =====
  startCarousel(): void {
    this.clearIntervals();
    if (this.destroyed || this.selected || !this.banners.length) return;
    this.showSlide(Math.min(this.currentSlide, this.banners.length - 1));
  }

  showSlide(index: number): void {
    this.clearIntervals();
    if (this.destroyed || this.selected || !this.banners.length || index < 0 || index >= this.banners.length) return;
    this.currentSlide = index;
    this.animateProgressBar();

    const duration = this.getCurrentSlideDuration();
    this.intervalId = setTimeout(() => {
      this.showSlide((index + 1) % this.banners.length);
    }, duration);
  }

  nextSlide(): void {
    this.showSlide((this.currentSlide + 1) % this.banners.length);
  }

  previousSlide(): void {
    this.showSlide(this.currentSlide === 0 ? this.banners.length - 1 : this.currentSlide - 1);
  }

  goToSlide(index: number): void {
    this.showSlide(index);
  }

  getCurrentSlideDuration(): number {
    const seconds = this.banners[this.currentSlide]?.timeSeconds;
    return typeof seconds === 'number' && Number.isFinite(seconds) && seconds > 0 ? seconds * 1000 : 5000;
  }

  animateProgressBar(): void {
    if (this.progressInterval !== undefined) {
      cancelAnimationFrame(this.progressInterval);
      this.progressInterval = undefined;
    }

    this.progressBars?.forEach(bar => {
      bar.nativeElement.style.width = '0%';
    });

    const duration = this.getCurrentSlideDuration();
    let startTime: number | undefined;

    this.ngZone.runOutsideAngular(() => {
      const updateProgress = (timestamp: number) => {
        if (this.destroyed || this.selected || !this.banners.length) {
          this.progressInterval = undefined;
          return;
        }
        const progressBar = this.progressBars?.get(this.currentSlide)?.nativeElement;

        // No primeiro ciclo os banners ainda podem estar sendo inseridos no DOM.
        if (!progressBar) {
          this.progressInterval = requestAnimationFrame(updateProgress);
          return;
        }

        startTime ??= timestamp;
        const progress = Math.min(((timestamp - startTime) / duration) * 100, 100);
        progressBar.style.width = `${progress}%`;

        if (progress < 100) {
          this.progressInterval = requestAnimationFrame(updateProgress);
        } else {
          this.progressInterval = undefined;
        }
      };

      this.progressInterval = requestAnimationFrame(updateProgress);
    });
  }

  clearIntervals(): void {
    if (this.intervalId) {
      clearTimeout(this.intervalId);
      this.intervalId = undefined;
    }
    if (this.progressInterval !== undefined) {
      cancelAnimationFrame(this.progressInterval);
      this.progressInterval = undefined;
    }
  }

  // ===== NEWS CAROUSEL =====
  startNewsAutoSlide(): void {
    this.newsAutoSlideInterval = setInterval(() => {
      this.nextNewsSlide();
    }, 8000); // 8 segundos por slide
  }

  nextNewsSlide(): void {
    if (this.currentNewsSlide < this.latestNews.length - 1) {
      this.currentNewsSlide++;
    } else {
      this.currentNewsSlide = 0;
    }
  }

  previousNewsSlide(): void {
    if (!this.latestNews.length) return;
    if (this.currentNewsSlide > 0) {
      this.currentNewsSlide--;
    } else {
      this.currentNewsSlide = this.latestNews.length - 1;
    }
  }

  goToNewsSlide(index: number): void {
    this.currentNewsSlide = index;
    this.clearNewsInterval();
    this.startNewsAutoSlide();
  }

  clearNewsInterval(): void {
    if (this.newsAutoSlideInterval) {
      clearInterval(this.newsAutoSlideInterval);
    }
  }

  // ===== NAVIGATION =====
  navegar(rota: string, queryParams?: any): void {
    this.router.navigate([`/${rota}`], { queryParams });
  }

  showBirthdays(): void {
    this.selected = 'birthdays';
    this.clearIntervals();
  }

  showMenu(): void {
    this.selected = 'menu';
    this.clearIntervals();
  }

  showEvents(): void {
    this.selected = 'events';
    this.clearIntervals();
  }

  resetSelection(): void {
    this.selected = null;
    this.startCarousel();
  }

  isVideo(mediaUrl?: string): boolean {
    return /\.(mp4|webm|mov)(\?.*)?$/i.test(mediaUrl || '');
  }
}

