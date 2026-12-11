import { createBrowserRouter, type RouteObject } from "react-router";
import { ROUTES } from "./shared/constants/routes";
import { Home } from "./pages/Home";
import { UserPage } from "./pages/UserPage";

export function Root() {
  return null;
}

function NotFound() {
  return null;
}

const homeRoutes: RouteObject[] = [{ index: true, Component: Home }];

export const router = createBrowserRouter([
  {
    Component: Root,
    children: [
      ...homeRoutes,
      { path: ROUTES.USER.PATH, Component: UserPage },
      { path: "*", Component: NotFound },
    ],
  },
]);
