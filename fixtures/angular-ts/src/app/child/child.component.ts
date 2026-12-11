import { Component } from "@angular/core";

@Component({
  selector: "app-child",
  standalone: true,
  template: `<button (click)="select()">Pick</button>`,
})
export class ChildComponent {
  selected = false;

  select(): void {
    this.selected = true;
  }
}
