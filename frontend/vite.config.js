import { fileURLToPath, URL } from "node:url";
import { defineConfig } from "vite";
import vue from "@vitejs/plugin-vue";

const backend = process.env.VITE_BACKEND_ORIGIN || "https://localhost:8443";
const adminProxyRoutes = [
  "/session",
  "/setup/status",
  "/setup",
  "/login",
  "/logout",
  "/users",
  "/api-keys",
  "/channels",
  "/logs",
  "/log-filter-options",
  "/stats",
  "/monitor",
  "/system-settings",
  "/web-search",
  "/model-providers",
  "/model-infos",
  "/model-catalog",
  "/discover-models",
  "/test-channel"
];

// 历史模式路由与后端管理接口共享 /admin/* 命名空间：
// 浏览器地址栏导航（Accept: text/html）交给 Vite 返回 SPA 入口，
// 只有 XHR/fetch/EventSource 才代理到后端，避免刷新 /admin/channels 被当成 API 调用。
function bypassDocumentNavigation(req) {
  const accept = req.headers.accept || "";
  if (accept.includes("text/html")) return "/admin/index.html";
  return undefined;
}

const proxy = Object.fromEntries(
  adminProxyRoutes.map((route) => [
    `/admin${route}`,
    {
      target: backend,
      changeOrigin: true,
      secure: false,
      bypass: bypassDocumentNavigation,
      rewrite: (path) => path.replace(/^\/admin(?=\/)/, "")
    }
  ])
);

export default defineConfig({
  base: "/admin/",
  plugins: [vue()],
  resolve: {
    alias: {
      "@": fileURLToPath(new URL("./src", import.meta.url))
    }
  },
  build: {
    outDir: "dist/admin",
    emptyOutDir: true,
    chunkSizeWarningLimit: 550,
    rollupOptions: {
      output: {
        // 页面 chunk 由路由动态 import 自然切分，这里只做依赖分组，
        // 不再按页面文件名手工指定，避免源码懒加载与产物分块脱节。
        manualChunks(id) {
          if (!id.includes("node_modules")) return;
          if (id.includes("echarts")) return "echarts";
          if (id.includes("@element-plus/icons-vue")) return "element-icons";
          if (id.includes("element-plus")) return "element";
          if (id.includes("@popperjs")) return "popper";
          if (id.includes("async-validator")) return "async-validator";
        }
      }
    }
  },
  server: {
    proxy
  }
});
