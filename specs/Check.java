import java.io.IOException;
import java.io.UncheckedIOException;
import java.net.ProxySelector;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Comparator;
import java.util.HexFormat;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import java.util.stream.Collectors;
import java.util.stream.Stream;

public class Check {
    static final String TOOLS_URL = "https://github.com/tlaplus/tlaplus/releases/download/v1.7.4/tla2tools.jar";
    static final String TOOLS_SHA256 = "936a262061c914694dfd669a543be24573c45d5aa0ff20a8b96b23d01e050e88";
    static final Path SPECS = Path.of("specs");
    static final Path TOOLS = Path.of("artifacts", "tla2tools-1.7.4.jar");

    record Run(String spec, String protocol, String invariant) {
        String name() {
            return spec + "/" + protocol;
        }
    }

    record Result(Run run, boolean ok, String summary, String output) { }

    public static void main(String[] args) throws Exception {
        if (!Files.isDirectory(SPECS)) {
            throw new IllegalStateException("Run from the repository root: java specs/Check.java [Spec...]");
        }
        ensureTools();

        var specs = args.length > 0 ? List.of(args) : listSpecs();
        var runs = new ArrayList<Run>();
        var problems = new ArrayList<String>();
        for (var spec : specs) {
            runs.addAll(plan(spec, problems));
        }

        var results = runs.parallelStream().map(Check::check).collect(Collectors.toList());
        for (var result : results) {
            System.out.println((result.ok() ? "ok    " : "FAIL  ") + result.run().name() + ": " + result.summary());
            if (!result.ok()) {
                System.out.println(result.output());
                problems.add(result.run().name() + ": " + result.summary());
            }
        }

        problems.forEach(problem -> System.err.println("error: " + problem));
        System.exit(problems.isEmpty() ? 0 : 1);
    }

    static List<String> listSpecs() throws IOException {
        try (var dirs = Files.list(SPECS)) {
            return dirs.filter(dir -> Files.exists(dir.resolve(dir.getFileName() + ".tla")))
                .map(dir -> dir.getFileName().toString()).sorted().collect(Collectors.toList());
        }
    }

    static List<Run> plan(String spec, List<String> problems) throws IOException {
        var tla = Files.readString(SPECS.resolve(spec).resolve(spec + ".tla"));
        var cfg = Files.readString(SPECS.resolve(spec).resolve(spec + ".cfg"));

        var mutations = new LinkedHashMap<String, String>();
        var record = Pattern.compile("^Mutations == \\[(.*?)^\\]", Pattern.MULTILINE | Pattern.DOTALL).matcher(tla);
        if (record.find()) {
            var entry = Pattern.compile("(\\w+)\\s*\\|->\\s*\"(\\w+)\"").matcher(record.group(1));
            while (entry.find()) {
                mutations.put(entry.group(1), entry.group(2));
            }
        }

        var invariants = Pattern.compile("^INVARIANTS (.+)$", Pattern.MULTILINE).matcher(cfg);
        if (invariants.find()) {
            for (var invariant : invariants.group(1).trim().split("\\s+")) {
                if (!invariant.equals("TypeOK") && !mutations.containsValue(invariant)) {
                    problems.add(spec + ": no mutation in Mutations violates " + invariant
                        + "; add one that reorders or drops a real step, or the invariant checks nothing.");
                }
            }
        }

        var runs = new ArrayList<Run>();
        runs.add(new Run(spec, protocolOf(cfg), null));
        mutations.forEach((protocol, invariant) -> runs.add(new Run(spec, protocol, invariant)));
        return runs;
    }

    static String protocolOf(String cfg) {
        Matcher protocol = Pattern.compile("^CONSTANT Protocol = \"(\\w+)\"$", Pattern.MULTILINE).matcher(cfg);
        if (!protocol.find()) {
            throw new IllegalStateException("A spec's .cfg must set CONSTANT Protocol = \"<passing protocol>\".");
        }
        return protocol.group(1);
    }

    static Result check(Run run) {
        Path work = null;
        try {
            work = Files.createTempDirectory("kiji-" + run.spec() + "-");
            var source = SPECS.resolve(run.spec());
            Files.copy(source.resolve(run.spec() + ".tla"), work.resolve(run.spec() + ".tla"));
            var cfg = Files.readString(source.resolve(run.spec() + ".cfg"))
                .replaceFirst("(?m)^CONSTANT Protocol = \"\\w+\"$", "CONSTANT Protocol = \"" + run.protocol() + "\"");
            Files.writeString(work.resolve(run.spec() + ".cfg"), cfg);

            var java = ProcessHandle.current().info().command().orElse("java");
            var process = new ProcessBuilder(java, "-XX:+UseParallelGC", "-cp", TOOLS.toAbsolutePath().toString(),
                    "tlc2.TLC", "-workers", "1", "-metadir", work.resolve("states").toString(),
                    "-config", run.spec() + ".cfg", run.spec() + ".tla")
                .directory(work.toFile()).redirectErrorStream(true).start();
            var output = new String(process.getInputStream().readAllBytes(), StandardCharsets.UTF_8);
            var code = process.waitFor();
            var lines = Arrays.asList(output.split("\\R"));

            if (run.invariant() == null) {
                var states = lines.stream().filter(line -> line.contains("distinct states found")).findFirst().orElse("");
                return code == 0 && lines.contains("Model checking completed. No error has been found.")
                    ? new Result(run, true, "passes (" + states.trim() + ")", output)
                    : new Result(run, false, "expected no violation, TLC exited " + code, output);
            }
            return code == 12 && lines.contains("Error: Invariant " + run.invariant() + " is violated.")
                ? new Result(run, true, "violates " + run.invariant() + " as required", output)
                : new Result(run, false, "expected a violation of " + run.invariant() + ", TLC exited " + code, output);
        } catch (IOException exception) {
            throw new UncheckedIOException(exception);
        } catch (InterruptedException exception) {
            Thread.currentThread().interrupt();
            throw new IllegalStateException(exception);
        } finally {
            delete(work);
        }
    }

    static void ensureTools() throws Exception {
        if (Files.exists(TOOLS) && sha256(TOOLS).equals(TOOLS_SHA256)) {
            return;
        }
        Files.createDirectories(TOOLS.getParent());
        var download = Files.createTempFile(TOOLS.getParent(), "tla2tools-", ".jar");
        try {
            var client = HttpClient.newBuilder().followRedirects(HttpClient.Redirect.NORMAL)
                .proxy(ProxySelector.getDefault()).build();
            var response = client.send(HttpRequest.newBuilder(URI.create(TOOLS_URL)).build(),
                HttpResponse.BodyHandlers.ofFile(download));
            if (response.statusCode() != 200) {
                throw new IOException("Downloading " + TOOLS_URL + " returned HTTP " + response.statusCode() + ".");
            }
            var digest = sha256(download);
            if (!digest.equals(TOOLS_SHA256)) {
                throw new IOException("Unexpected SHA-256 " + digest + " for " + TOOLS_URL + ".");
            }
            Files.move(download, TOOLS, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        } finally {
            Files.deleteIfExists(download);
        }
    }

    static String sha256(Path path) throws Exception {
        return HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(path)));
    }

    static void delete(Path directory) {
        if (directory == null) {
            return;
        }
        try (Stream<Path> paths = Files.walk(directory)) {
            for (var path : paths.sorted(Comparator.reverseOrder()).collect(Collectors.toList())) {
                Files.deleteIfExists(path);
            }
        } catch (IOException exception) {
            throw new UncheckedIOException(exception);
        }
    }
}
