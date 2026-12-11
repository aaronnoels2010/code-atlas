import { Component } from "@angular/core";
import { ChildComponent } from "./child/child.component";

@Component({
  selector: "app-root",
  standalone: true,
  imports: [ChildComponent],
  templateUrl: "./app.component.html",
})
export class AppComponent {
  title = "Demo";

  onChildPicked(): void {}
}
