const path = require("path");
const MOD = require("./mod.json");
const MiniCssExtractPlugin = require("mini-css-extract-plugin");

// Output goes to ./build; the csproj copies it next to the DLL on deploy.
const OUTPUT_DIR = process.env.IMT_UI_OUT || path.join(__dirname, "build");

module.exports = {
  mode: "production",
  performance: { hints: false },
  entry: { [MOD.id]: "./src/index.tsx" },
  externalsType: "window",
  externals: {
    react: "React",
    "react-dom": "ReactDOM",
    "cs2/modding": "cs2/modding",
    "cs2/api": "cs2/api",
    "cs2/bindings": "cs2/bindings",
    "cs2/l10n": "cs2/l10n",
    "cs2/ui": "cs2/ui",
    "cs2/input": "cs2/input",
    "cs2/utils": "cs2/utils",
    "cohtml/cohtml": "cohtml/cohtml",
  },
  module: {
    rules: [
      { test: /\.tsx?$/, use: "ts-loader", exclude: /node_modules/ },
      {
        test: /\.s?css$/,
        include: path.join(__dirname, "src"),
        use: [
          MiniCssExtractPlugin.loader,
          { loader: "css-loader", options: { url: true, importLoaders: 1, modules: { auto: true, exportLocalsConvention: "camelCase", localIdentName: "imt-[local]_[hash:base64:3]" } } },
          // Expanded output: Gameface rejects some of what CSS minifiers emit (hsla...).
          { loader: "sass-loader", options: { api: "modern", sassOptions: { style: "expanded" } } },
        ],
      },
      // coui://ui-mods/ is shared by all mods: namespace and hash every bundled image.
      { test: /\.(png|jpe?g|gif|svg)$/i, type: "asset/resource", generator: { filename: "images/imt/[name].[contenthash:6][ext]" } },
    ],
  },
  resolve: {
    extensions: [".tsx", ".ts", ".js"],
    modules: ["node_modules", path.join(__dirname, "src")],
    alias: { "mod.json": path.resolve(__dirname, "mod.json") },
  },
  output: {
    path: path.resolve(__dirname, OUTPUT_DIR),
    library: { type: "module" },
    publicPath: "coui://ui-mods/",
    // Never clean a custom output: it is the deployed mod folder, which holds the DLLs too.
    clean: !process.env.IMT_UI_OUT,
  },
  experiments: { outputModule: true },
  plugins: [new MiniCssExtractPlugin()],
};
